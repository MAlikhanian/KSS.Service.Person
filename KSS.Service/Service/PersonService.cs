using System.Security.Claims;
using System.Text.RegularExpressions;
using AutoMapper;
using KSS.Dto;
using KSS.Entity;
using KSS.Helper.Model;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using Microsoft.AspNetCore.Http;

namespace KSS.Service.Service
{
    public class PersonService : BaseService<Person, PersonDto, PersonDto, PersonDto>, IPersonService
    {
        /// <summary>NationalId must be exactly 10 English (ASCII) digits.</summary>
        private static readonly Regex NationalIdPattern = new(@"^[0-9]{10}$", RegexOptions.Compiled);

        private readonly IPersonRepository _personRepository;
        private readonly ITranslationRepository _translationRepository;
        private readonly IAccessRepository _accessRepository;
        private readonly IRoleAccessRepository _roleAccessRepository;
        private readonly IAccessService _accessService;
        private readonly IPersonAccessChecker _accessChecker;
        private readonly IEmploymentRepository _employmentRepository;
        private readonly ICurrentCompany _currentCompany;
        private readonly ICompanyPersonService _companyPersonService;
        private readonly ICompanyPersonRepository _companyPersonRepository;
        private readonly IHttpContextAccessor? _httpContextAccessor;

        public PersonService(
            IMapper mapper,
            IPersonRepository repository,
            ITranslationRepository translationRepository,
            IAccessRepository accessRepository,
            IRoleAccessRepository roleAccessRepository,
            IAccessService accessService,
            IPersonAccessChecker accessChecker,
            IEmploymentRepository employmentRepository,
            ICurrentCompany currentCompany,
            ICompanyPersonService companyPersonService,
            ICompanyPersonRepository companyPersonRepository,
            IHttpContextAccessor? httpContextAccessor = null) : base(mapper, repository)
        {
            _personRepository = repository;
            _translationRepository = translationRepository;
            _accessRepository = accessRepository;
            _roleAccessRepository = roleAccessRepository;
            _accessService = accessService;
            _accessChecker = accessChecker;
            _employmentRepository = employmentRepository;
            _currentCompany = currentCompany;
            _companyPersonService = companyPersonService;
            _companyPersonRepository = companyPersonRepository;
            _httpContextAccessor = httpContextAccessor;
        }

        // FindAsync — row-level visibility guard. Mirrors the rules in
        // ToListAsync via the shared PersonAccessChecker so the visible set
        // is identical whether reached through list or detail. After the
        // guard, delegates to the repo (which now does the light include).
        public override async Task<Person> FindAsync(Filter id)
        {
            var personId = (Guid)KSS.Helper.Assistant.FilterGetValue(id);
            await _accessChecker.EnsureCanSeeAsync(personId);

            // Tenant scoping: when a company is selected (X-Company-Id), the caller
            // must belong to it and the person must be assigned to it.
            if (_currentCompany.CompanyId is Guid companyId)
            {
                var callerId = GetCallerPersonId();
                if (callerId == null || !await _companyPersonService.IsAssignedAsync(companyId, callerId.Value))
                    throw new KSS.Helper.BusinessRuleException("شما به شرکت انتخاب‌شده دسترسی ندارید.");
                if (!await _companyPersonService.IsAssignedAsync(companyId, personId))
                    throw new KSS.Helper.BusinessRuleException("این شخص به شرکت انتخاب‌شده تعلق ندارد.");
            }

            return await _personRepository.FindAsync(id);
        }

        private Guid? GetCallerPersonId()
        {
            var user = _httpContextAccessor?.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return null;
            var raw = user.FindFirstValue("personId") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var id) ? id : null;
        }

        private List<Guid> GetCallerRoleIds()
        {
            var user = _httpContextAccessor?.HttpContext?.User;
            if (user?.Identity?.IsAuthenticated != true) return new List<Guid>();
            return user.FindAll("roleId")
                .Select(c => Guid.TryParse(c.Value, out var id) ? id : Guid.Empty)
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();
        }

        // ─── Raw-entity updates store only a canonical national code ───
        // UpdateDto below never copies NationalId; these two write the whole entity. A code that
        // is CHANGED is canonicalised (Persian digits would otherwise be stored as '?'); a code
        // sent back exactly as stored is left alone, so editing other fields of a person whose
        // stored code predates the check never fails on it.
        public override void Update(Person item, bool saveChanges = true)
        {
            item.NationalId = CanonicalIfChanged(item);
            base.Update(item, saveChanges);
        }

        public override void UpdateRange(IEnumerable<Person> items, bool saveChanges = true)
        {
            var list = items.ToList();
            foreach (var item in list) item.NationalId = CanonicalIfChanged(item);
            base.UpdateRange(list, saveChanges);
        }

        private string CanonicalIfChanged(Person item)
        {
            // A scalar projection: read without tracking, so the Update that follows can attach the item.
            var stored = _personRepository.InitialIQueryable()
                .Where(p => p.Id == item.Id)
                .Select(p => p.NationalId)
                .FirstOrDefault();
            if (stored != null && stored == item.NationalId) return stored;
            return KSS.Helper.NationalCode.Canonicalize(item.NationalId)
                ?? throw new KSS.Helper.BusinessRuleException("INVALID_NATIONAL_ID");
        }

        // ─── Lock NationalId on update — preserve existing value ───
        public override void UpdateDto(PersonDto item, bool saveChanges = true)
        {
            var existing = _personRepository.Find(item.Id);
            if (existing == null) return;

            // ─── Enforce per-section information-level access ───
            var callerId = GetCallerPersonId();
            if (callerId.HasValue)
            {
                var levels = _accessService.GetLevelsAsync(existing.Id, callerId.Value)
                    .GetAwaiter().GetResult();
                if (levels.Information < 2)
                    throw new KSS.Helper.BusinessRuleException("شما اجازه ویرایش این شخص را ندارید");
            }

            // Selectively patch fields. NationalId is intentionally NOT copied — preserved from existing.
            existing.SexId = item.SexId;
            existing.PreferredLanguageId = item.PreferredLanguageId;
            existing.DateOfBirth = item.DateOfBirth;
            // Optional lookups: a 0 from the client means "unset" → store NULL
            // (MaritalStatusId is FK-constrained, so a 0 would violate it).
            existing.BirthCountryId = NullIfZero(item.BirthCountryId);
            existing.BirthRegionId = NullIfZero(item.BirthRegionId);
            existing.BirthCityId = NullIfZero(item.BirthCityId);
            existing.BirthCertificateNumber = item.BirthCertificateNumber;
            existing.BirthCertificateSeriesNumber = item.BirthCertificateSeriesNumber;
            existing.BirthCertificateSeriesLetterId = NullIfZero(item.BirthCertificateSeriesLetterId);
            existing.BirthCertificateSerial = item.BirthCertificateSerial;
            existing.BirthCertificateIssueCountryId = NullIfZero(item.BirthCertificateIssueCountryId);
            existing.BirthCertificateIssueRegionId = NullIfZero(item.BirthCertificateIssueRegionId);
            existing.BirthCertificateIssueCityId = NullIfZero(item.BirthCertificateIssueCityId);
            existing.MaritalStatusId = NullIfZero(item.MaritalStatusId);
            existing.ReligionId = item.ReligionId;
            existing.PassportNumber = item.PassportNumber;
            existing.MilitaryServiceStatusId = item.MilitaryServiceStatusId;
            existing.MilitaryServiceLocationId = item.MilitaryServiceLocationId;
            existing.InsuranceTypeId = item.InsuranceTypeId;
            existing.InsuranceNumber = item.InsuranceNumber;
            // CreatedAt preserved; UpdatedAt set by ApplyEntityDefaults.

            if (saveChanges) _personRepository.SaveChanges();
        }

        // Optional lookup fields: treat a client-sent 0 (an unselected dropdown)
        // as "unset" so it is stored as NULL rather than 0 (which would violate
        // the MaritalStatus FK and is meaningless for the birth-location refs).
        private static short? NullIfZero(short? value) => value is null or 0 ? null : value;
        private static int? NullIfZero(int? value) => value is null or 0 ? null : value;
        private static byte? NullIfZero(byte? value) => value is null or 0 ? null : value;

        // ─── Filter persons by caller's access ───
        // A person is visible to the caller if any of:
        //   • Person.Id == caller (always see yourself)
        //   • a personal Access row links caller → person
        //   • a RoleAccess row scoped to that person matches the caller's role
        //   • a RoleAccess row with PersonId == NULL (global) matches the caller's role
        //     → caller can see ALL persons (e.g. SuperAdmin, PersonAdmin)
        public override async Task<IEnumerable<Person>> ToListAsync()
        {
            var callerId = GetCallerPersonId();
            if (callerId == null) return new List<Person>();

            var roleIds = GetCallerRoleIds();
            var all = (await _personRepository.ToListAsync()).ToList();

            // Access-visible set (existing per-person / role rules).
            IEnumerable<Person> visible;

            var globalCount = roleIds.Count > 0
                ? await _roleAccessRepository.CountAsync(ra => ra.PersonId == null && roleIds.Contains(ra.GrantedToRoleId))
                : 0;

            if (globalCount > 0)
            {
                // Global role grants: caller can see everyone.
                visible = all;
            }
            else
            {
                var allowedOwnerIds = (await _accessRepository.ToListAsync(pa => pa.GrantedToPersonId == callerId.Value))
                    .Select(pa => pa.PersonId)
                    .Distinct()
                    .ToHashSet();
                allowedOwnerIds.Add(callerId.Value);

                // Per-person role grants — pulls in any person reachable via RoleAccess.
                if (roleIds.Count > 0)
                {
                    var roleScoped = await _roleAccessRepository.ToListAsync(
                        ra => ra.PersonId != null && roleIds.Contains(ra.GrantedToRoleId));
                    foreach (var row in roleScoped)
                        if (row.PersonId.HasValue) allowedOwnerIds.Add(row.PersonId.Value);
                }

                visible = all.Where(p => allowedOwnerIds.Contains(p.Id));
            }

            // Tenant scoping: when a company is selected (X-Company-Id) and the
            // caller belongs to it, narrow to persons assigned to that company.
            if (_currentCompany.CompanyId is Guid companyId)
            {
                if (!await _companyPersonService.IsAssignedAsync(companyId, callerId.Value))
                    return new List<Person>();
                var companyPersonIds = (await _companyPersonService.ListPersonIdsByCompanyAsync(companyId)).ToHashSet();
                visible = visible.Where(p => companyPersonIds.Contains(p.Id));
            }

            return visible.ToList();
        }

        public async Task<PersonDto> CreatePersonWithTranslationAsync(CreatePersonWithTranslationDto request)
        {
            // NationalId must be exactly 10 English (ASCII) digits. Reject anything
            // else up-front with a clean INVALID_NATIONAL_ID code instead of a 500.
            var nationalId = request.NationalId?.Trim();
            if (string.IsNullOrEmpty(nationalId) || !NationalIdPattern.IsMatch(nationalId))
                throw new KSS.Helper.BusinessRuleException("INVALID_NATIONAL_ID");

            // The canonical form: a valid check digit and not one repeated digit.
            nationalId = KSS.Helper.NationalCode.Canonicalize(nationalId)
                ?? throw new KSS.Helper.BusinessRuleException("INVALID_NATIONAL_ID");

            // A caller with no signed-in user is the Auth service's sign-up. Its birth date is
            // the one the person entered, required: a sign-up never stores the placeholder, so a
            // retry after a failed sign-up finds this person again with a matching date and links.
            var callerId = GetCallerPersonId();
            var signupDateOfBirth = callerId.HasValue ? (DateTime?)null : SignupRules.RequireDateOfBirth(request.DateOfBirth);

            // Reject duplicates up-front, against the code and its leading-zero-stripped forms:
            // a person stored without her leading zeros is a duplicate here too, never created twice.
            // The unique index on NationalId is the backstop.
            var variants = KSS.Helper.NationalCode.Variants(nationalId);
            if (await _personRepository.CountAsync(p => variants.Contains(p.NationalId)) > 0)
                throw new KSS.Helper.BusinessRuleException("DUPLICATE_NATIONAL_ID");

            var person = new Person
            {
                Id = Guid.CreateVersion7(),
                SexId = request.SexId,
                PreferredLanguageId = request.PreferredLanguageId,
                NationalId = nationalId,
                DateOfBirth = signupDateOfBirth ?? request.DateOfBirth ?? SignupRules.PlaceholderDateOfBirth,
                // Optional lookups: a 0 from the client means "unset" → store NULL
                // (MaritalStatusId is FK-constrained, so a 0 would violate it).
                BirthCountryId = NullIfZero(request.BirthCountryId),
                BirthRegionId = NullIfZero(request.BirthRegionId),
                BirthCityId = NullIfZero(request.BirthCityId),
                BirthCertificateNumber = request.BirthCertificateNumber,
                BirthCertificateSeriesNumber = request.BirthCertificateSeriesNumber,
                BirthCertificateSeriesLetterId = NullIfZero(request.BirthCertificateSeriesLetterId),
                BirthCertificateSerial = request.BirthCertificateSerial,
                BirthCertificateIssueCountryId = NullIfZero(request.BirthCertificateIssueCountryId),
                BirthCertificateIssueRegionId = NullIfZero(request.BirthCertificateIssueRegionId),
                BirthCertificateIssueCityId = NullIfZero(request.BirthCertificateIssueCityId),
                MaritalStatusId = NullIfZero(request.MaritalStatusId),
                ReligionId = request.ReligionId,
                PassportNumber = request.PassportNumber,
                MilitaryServiceStatusId = request.MilitaryServiceStatusId,
                MilitaryServiceLocationId = request.MilitaryServiceLocationId,
                InsuranceTypeId = request.InsuranceTypeId,
                InsuranceNumber = request.InsuranceNumber
                // CreatedAt, CreatedBy auto-set by ApplyEntityDefaults; UpdatedAt stays NULL on insert
            };

            // Save person without committing yet
            await _personRepository.AddAsync(person, false);

            // Create each translation (FA, EN) — save all without committing
            var validTranslations = request.Translations
                .Where(tr => !string.IsNullOrWhiteSpace(tr.FirstName) || !string.IsNullOrWhiteSpace(tr.LastName))
                .ToList();

            for (var i = 0; i < validTranslations.Count; i++)
            {
                var tr = validTranslations[i];
                var translation = new Translation
                {
                    PersonId = person.Id,
                    LanguageId = tr.LanguageId,
                    FirstName = tr.FirstName,
                    LastName = tr.LastName,
                    FatherName = tr.FatherName
                };

                // Don't commit here — we still need to add the access row.
                await _translationRepository.AddAsync(translation, false);
            }

            // Auto-grant Edit access on every section to creator (so they can see/edit the new person).
            // The creator is automatically the owner anyway via personId == callerId, but we also
            // emit explicit rows to keep the access table self-describing.
            if (callerId.HasValue && callerId.Value != person.Id)
            {
                foreach (var sectionId in new byte[] { AccessSectionId.Information, AccessSectionId.Assets, AccessSectionId.Access, AccessSectionId.Security })
                {
                    var access = new Access
                    {
                        PersonId = person.Id,
                        GrantedToPersonId = callerId.Value,
                        SectionId = sectionId,
                        Level = 2, // Edit
                        // Id, CreatedAt, UpdatedAt, CreatedBy populated by ApplyEntityDefaults.
                    };
                    await _accessRepository.AddAsync(access, false);
                }
            }

            // Tenant membership: assign the new person to the caller's ACTIVE company
            // (X-Company-Id). Skipped when there's no company context — e.g. Auth
            // self-registration calls this service-to-service with no header — so signup
            // keeps working. Added to the same batch; the SaveChangesAsync below commits it.
            if (_currentCompany.CompanyId is Guid activeCompanyId)
            {
                await _companyPersonRepository.AddAsync(new CompanyPerson
                {
                    Id = Guid.CreateVersion7(),
                    CompanyId = activeCompanyId,
                    PersonId = person.Id,
                    CreatedBy = callerId ?? person.Id,
                }, false);
            }

            // Commit everything in one batch.
            await _personRepository.SaveChangesAsync();

            return _mapper.Map<PersonDto>(person);
        }

        /// <summary>
        /// Person ids the caller may see BY TENANCY: everyone assigned to any company the
        /// caller is assigned to, plus the caller. Used by the three bypass-access list
        /// endpoints below.
        ///
        /// This is deliberately NOT the access filter — Directory/Employments/Demographics
        /// bypass that on purpose, because the access-grant picker must be able to offer a
        /// person the caller has no access to yet. Tenancy is a separate guard, applied here as well.
        ///
        /// Derived from the caller's OWN CompanyPerson rows, not from the client-supplied
        /// X-Company-Id header, so it holds even when no company is selected. An unresolved
        /// caller, or one assigned to no company, sees only themselves — it fails closed.
        /// </summary>
        private async Task<HashSet<Guid>> TenantVisiblePersonIdsAsync()
        {
            var callerId = GetCallerPersonId();
            if (callerId == null) return new HashSet<Guid>();

            var visible = new HashSet<Guid> { callerId.Value };
            foreach (var companyId in await _companyPersonService.ListCompanyIdsByPersonAsync(callerId.Value))
                foreach (var personId in await _companyPersonService.ListPersonIdsByCompanyAsync(companyId))
                    visible.Add(personId);

            return visible;
        }

        /// <summary>
        /// Minimal info for persons in the caller's own companies — bypasses the ACCESS
        /// filter on purpose (the access-grant picker must be able to offer a person the
        /// caller cannot see yet) but is TENANT-SCOPED. Only Id, NationalId and translation
        /// names are exposed. Profile details still require PersonAccess via the regular
        /// endpoints.
        /// </summary>
        public async Task<IEnumerable<PersonDirectoryDto>> ListDirectoryAsync()
        {
            var allowedPersonIds = await TenantVisiblePersonIdsAsync();
            var persons = (await _personRepository.ToListAsync())
                .Where(p => allowedPersonIds.Contains(p.Id));
            var translations = await _translationRepository.ToListAsync();
            var trByPerson = translations
                .GroupBy(t => t.PersonId)
                .ToDictionary(g => g.Key, g => g.ToList());

            return persons
                .Select(p => new PersonDirectoryDto
                {
                    Id = p.Id,
                    NationalId = p.NationalId ?? string.Empty,
                    CreatedBy = p.CreatedBy,
                    CreatedAt = p.CreatedAt,
                    Translations = trByPerson.TryGetValue(p.Id, out var trs)
                        ? trs.Select(t => new PersonDirectoryTranslationDto
                        {
                            LanguageId = t.LanguageId,
                            FirstName = t.FirstName ?? string.Empty,
                            LastName = t.LastName ?? string.Empty,
                        }).ToList()
                        : new List<PersonDirectoryTranslationDto>(),
                })
                .ToList();
        }

        /// <summary>
        /// Company-scoped directory: minimal info for persons assigned to the
        /// caller's ACTIVE company (X-Company-Id). Returns EMPTY when no company
        /// is selected, or the caller is not assigned to it. Used by Cash Advance
        /// person pickers so they only list persons in the caller's company.
        /// </summary>
        public async Task<IEnumerable<PersonDirectoryDto>> ListDirectoryByCompanyAsync()
        {
            if (_currentCompany.CompanyId is not Guid companyId)
                return new List<PersonDirectoryDto>();

            var callerId = GetCallerPersonId();
            if (callerId == null || !await _companyPersonService.IsAssignedAsync(companyId, callerId.Value))
                return new List<PersonDirectoryDto>();

            var companyPersonIds = (await _companyPersonService.ListPersonIdsByCompanyAsync(companyId)).ToHashSet();

            var persons = (await _personRepository.ToListAsync())
                .Where(p => companyPersonIds.Contains(p.Id));
            var translations = await _translationRepository.ToListAsync();
            var trByPerson = translations
                .GroupBy(t => t.PersonId)
                .ToDictionary(g => g.Key, g => g.ToList());

            return persons
                .Select(p => new PersonDirectoryDto
                {
                    Id = p.Id,
                    NationalId = p.NationalId ?? string.Empty,
                    CreatedBy = p.CreatedBy,
                    CreatedAt = p.CreatedAt,
                    Translations = trByPerson.TryGetValue(p.Id, out var trs)
                        ? trs.Select(t => new PersonDirectoryTranslationDto
                        {
                            LanguageId = t.LanguageId,
                            FirstName = t.FirstName ?? string.Empty,
                            LastName = t.LastName ?? string.Empty,
                        }).ToList()
                        : new List<PersonDirectoryTranslationDto>(),
                })
                .ToList();
        }

        // Employment rows for persons in the caller's own companies (minimal shape) for
        // cross-service reporting — mirrors ListDirectoryAsync. Bypasses the per-caller
        // ACCESS filter on purpose; tenant-scoped via TenantVisiblePersonIdsAsync.
        public async Task<IEnumerable<EmploymentDirectoryDto>> ListEmploymentsAsync()
        {
            var allowedPersonIds = await TenantVisiblePersonIdsAsync();
            var employments = (await _employmentRepository.ToListAsync())
                .Where(e => allowedPersonIds.Contains(e.PersonId));
            return employments
                .Select(e => new EmploymentDirectoryDto
                {
                    Id = e.Id,
                    PersonId = e.PersonId,
                    CompanyId = e.CompanyId,
                    EmploymentPositionId = e.EmploymentPositionId,
                    FromDate = e.FromDate,
                    ToDate = e.ToDate,
                    IsActive = e.IsActive,
                })
                .ToList();
        }

        // Per-person demographics (sex, date of birth) for persons in the caller's own
        // companies, for cross-service reporting — mirrors ListDirectoryAsync. Bypasses
        // the per-caller ACCESS filter on purpose; tenant-scoped.
        public async Task<IEnumerable<PersonDemographicsDto>> ListDemographicsAsync()
        {
            var allowedPersonIds = await TenantVisiblePersonIdsAsync();
            var persons = (await _personRepository.ToListAsync())
                .Where(p => allowedPersonIds.Contains(p.Id));
            return persons
                .Select(p => new PersonDemographicsDto
                {
                    Id = p.Id,
                    SexId = p.SexId,
                    DateOfBirth = p.DateOfBirth,
                })
                .ToList();
        }

        public async Task<PersonDirectoryDto?> GetSelfAsync()
        {
            var callerId = GetCallerPersonId();
            if (callerId == null) return null;

            var person = await _personRepository.SingleOrDefaultAsync(p => p.Id == callerId.Value);
            if (person == null) return null;

            var translations = (await _translationRepository.ToListAsync(t => t.PersonId == callerId.Value))
                .Select(t => new PersonDirectoryTranslationDto
                {
                    LanguageId = t.LanguageId,
                    FirstName = t.FirstName ?? string.Empty,
                    LastName = t.LastName ?? string.Empty,
                })
                .ToList();

            return new PersonDirectoryDto
            {
                Id = person.Id,
                NationalId = person.NationalId ?? string.Empty,
                CreatedBy = person.CreatedBy,
                CreatedAt = person.CreatedAt,
                Translations = translations,
            };
        }

        public async Task<List<PersonNameDto>> GetNamesByIdsAsync(IReadOnlyCollection<Guid> ids, short languageId = 12)
        {
            if (ids == null || ids.Count == 0) return new List<PersonNameDto>();

            var idList = ids.Distinct().ToList();
            var persons = (await _personRepository.ToListAsync(p => idList.Contains(p.Id))).ToList();
            if (persons.Count == 0) return new List<PersonNameDto>();

            var personIds = persons.Select(p => p.Id).ToList();
            var trByPerson = (await _translationRepository.ToListAsync(t => personIds.Contains(t.PersonId)))
                .GroupBy(t => t.PersonId)
                .ToDictionary(g => g.Key, g => g.ToList());

            return persons
                .Select(p =>
                {
                    var trs = trByPerson.TryGetValue(p.Id, out var list) ? list : null;
                    var tr = trs?.FirstOrDefault(t => t.LanguageId == languageId) ?? trs?.FirstOrDefault();
                    return new PersonNameDto
                    {
                        Id = p.Id,
                        NationalId = p.NationalId ?? string.Empty,
                        FirstName = tr?.FirstName ?? string.Empty,
                        LastName = tr?.LastName ?? string.Empty,
                    };
                })
                .ToList();
        }

        /// <summary>
        /// Exact lookup of ONE person by national code, for filing a case.
        /// </summary>
        public async Task<PersonLookupResultDto> LookupByNationalCodeAsync(string? nationalCode, short languageId = 12)
        {
            var code = KSS.Helper.NationalCode.Normalize(nationalCode);
            if (string.IsNullOrEmpty(code) || !NationalIdPattern.IsMatch(code))
                throw new KSS.Helper.BusinessRuleException("INVALID_NATIONAL_ID");

            // Deliberately reads across ALL companies and bypasses the per-caller access
            // filter: the person being filed on may already be recorded under another
            // company. The route is gated by the case-modify permission and returns only
            // the fields a case needs. There is no IsActive/DeletedAt filter either, so this
            // covers every row the unique index on NationalId covers: any row that would
            // block CreateForCaseAsync is a row this finds.
            // The match is exact against the code and its leading-zero-stripped forms, which
            // finds codes stored without their leading zeros. Take(2) rather than a single-row
            // read: two rows means the number is not unique (for instance the same number
            // stored in two paddings), and the caller gets a conflict instead of one picked.
            var variants = KSS.Helper.NationalCode.Variants(code);
            var matches = (await _personRepository.ToListAsync(
                    _personRepository.InitialIQueryable().Where(p => variants.Contains(p.NationalId)).Take(2)))
                .ToList();

            if (matches.Count > 1) return new PersonLookupResultDto { Duplicate = true };
            if (matches.Count == 0) return new PersonLookupResultDto { Found = false };

            var person = matches[0];
            var translations = await _translationRepository.ToListAsync(t => t.PersonId == person.Id);
            return new PersonLookupResultDto
            {
                Found = true,
                // The canonical 10-digit form is returned, not a shorter stored one.
                Person = ToPersonForCase(person, code, PickTranslation(translations, languageId)),
            };
        }

        /// <summary>
        /// Creates a person for a case: the Person row and ONE translation, nothing else.
        /// </summary>
        public async Task<PersonForCaseDto> CreateForCaseAsync(CreatePersonForCaseDto request)
        {
            var code = KSS.Helper.NationalCode.Normalize(request.NationalCode);
            if (string.IsNullOrEmpty(code) || !NationalIdPattern.IsMatch(code))
                throw new KSS.Helper.BusinessRuleException("INVALID_NATIONAL_ID");

            var languageId = request.LanguageId ?? 0;
            if (languageId != 10 && languageId != 12)
                throw new KSS.Helper.BusinessRuleException("INVALID_LANGUAGE_ID");

            // Model validation already requires these; checked again so the service never
            // falls back to a default if it is called some other way.
            if (request.DateOfBirth is not DateTime dateOfBirth
                || request.SexId is not byte sexId || sexId == 0
                || string.IsNullOrWhiteSpace(request.FirstName)
                || string.IsNullOrWhiteSpace(request.LastName))
                throw new KSS.Helper.BusinessRuleException("VALIDATION_ERROR");

            // A birth date is a calendar date. A value carrying a time of day has been shifted
            // by a time-zone offset somewhere on the way, so it is refused rather than truncated.
            if (dateOfBirth.TimeOfDay != TimeSpan.Zero)
                throw new KSS.Helper.BusinessRuleException("INVALID_DATE_OF_BIRTH");

            // Checked first so the caller gets a clean code, against the SAME set the lookup
            // matches (the code and its leading-zero-stripped forms): a person stored without
            // her leading zeros is a duplicate here and is found by the lookup, never created
            // twice. The unique index on NationalId is the backstop; a concurrent create that
            // wins the race is mapped to the same code at SaveChanges below.
            var variants = KSS.Helper.NationalCode.Variants(code);
            if (await _personRepository.CountAsync(p => variants.Contains(p.NationalId)) > 0)
                throw new KSS.Helper.BusinessRuleException("DUPLICATE_NATIONAL_ID");

            var person = new Person
            {
                Id = Guid.CreateVersion7(),
                SexId = sexId,
                PreferredLanguageId = languageId,
                NationalId = code,
                DateOfBirth = dateOfBirth.Date,
                // Every other field is left unset, exactly as the existing create path leaves a
                // field its caller did not send. Nothing here invents a fact about the person.
            };
            await _personRepository.AddAsync(person, false);

            var translation = new Translation
            {
                PersonId = person.Id,
                LanguageId = languageId,
                FirstName = request.FirstName.Trim(),
                LastName = request.LastName.Trim(),
                FatherName = string.IsNullOrWhiteSpace(request.FatherName) ? null : request.FatherName.Trim(),
            };
            await _translationRepository.AddAsync(translation, false);

            // No access rows and no company link: this records who the person is, not who may
            // see them. Person and translation commit together in one unit of work.
            try
            {
                await _personRepository.SaveChangesAsync();
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateException ex)
                when (KSS.Helper.SqlExceptionHandler.GetErrorCode(ex) == "DUPLICATE_NATIONAL_ID")
            {
                throw new KSS.Helper.BusinessRuleException("DUPLICATE_NATIONAL_ID");
            }

            return ToPersonForCase(person, code, translation);
        }

        // Names in the requested language; otherwise any available translation, lowest
        // language id first so the choice is stable between calls.
        private static Translation? PickTranslation(IEnumerable<Translation> translations, short languageId)
        {
            var list = translations.ToList();
            return list.FirstOrDefault(t => t.LanguageId == languageId)
                ?? list.OrderBy(t => t.LanguageId).FirstOrDefault();
        }

        private static PersonForCaseDto ToPersonForCase(Person person, string canonicalCode, Translation? translation) => new()
        {
            Id = person.Id,
            NationalCode = canonicalCode,
            FirstName = translation?.FirstName ?? string.Empty,
            LastName = translation?.LastName ?? string.Empty,
            FatherName = translation?.FatherName,
            DateOfBirth = person.DateOfBirth,
            SexId = person.SexId,
        };

        /// <summary>
        /// Distinct list of UserIds that appear as Person.CreatedBy across the
        /// ENTIRE Person table. Calls the repository directly so it bypasses
        /// the overridden ToListAsync's per-user access filter — every caller
        /// gets the same global result. Empty Guids are excluded.
        /// </summary>
        public async Task<List<Guid>> GetDistinctCreatorIdsAsync()
        {
            var persons = await _personRepository.ToListAsync();
            return persons
                .Select(p => p.CreatedBy)
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Upsert translations for an existing person.
        /// Determines add vs update per language (like company pattern).
        /// </summary>
        public async Task UpsertTranslationsAsync(UpsertTranslationsDto dto)
        {
            var existing = _translationRepository.ToList(
                t => t.PersonId == dto.PersonId);
            var existingByLang = existing.ToDictionary(t => t.LanguageId);

            foreach (var tr in dto.Translations)
            {
                if (string.IsNullOrWhiteSpace(tr.FirstName) && string.IsNullOrWhiteSpace(tr.LastName))
                    continue;

                if (existingByLang.TryGetValue(tr.LanguageId, out var existingTranslation))
                {
                    // English (LanguageId == 10) is locked once a row exists.
                    if (tr.LanguageId == 10)
                        throw new KSS.Helper.BusinessRuleException("نام انگلیسی پس از ثبت قابل تغییر نیست");

                    // Update tracked entity properties — no need to call Update(),
                    // EF change tracker already detects the modifications
                    existingTranslation.FirstName = tr.FirstName;
                    existingTranslation.LastName = tr.LastName;
                    existingTranslation.FatherName = tr.FatherName;
                }
                else
                {
                    var entity = new Translation
                    {
                        PersonId = dto.PersonId,
                        LanguageId = tr.LanguageId,
                        FirstName = tr.FirstName,
                        LastName = tr.LastName,
                        FatherName = tr.FatherName
                    };
                    await _translationRepository.AddAsync(entity, false);
                }
            }

            // Save all changes in one batch
            await _translationRepository.SaveChangesAsync();
        }
    }
}
