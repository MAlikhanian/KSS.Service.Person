using KSS.Dto;
using KSS.Entity;

namespace KSS.Service.IService
{
    public interface IPersonService : IBaseService<Person, PersonDto, PersonDto, PersonDto>
    {
        Task<PersonDto> CreatePersonWithTranslationAsync(CreatePersonWithTranslationDto request);
        Task UpsertTranslationsAsync(UpsertTranslationsDto dto);

        /// <summary>
        /// Returns ALL persons with minimal info only (Id, NationalId,
        /// translation names) — bypasses the access filter. Used by features
        /// like the access-grant dropdown that need to pick from every person.
        /// Profile details remain access-protected via the regular endpoints.
        /// </summary>
        Task<IEnumerable<PersonDirectoryDto>> ListDirectoryAsync();

        /// <summary>
        /// Company-scoped directory — persons assigned to the caller's active
        /// company (X-Company-Id). Empty when no company is selected or the
        /// caller isn't assigned to it. Used by Cash Advance person pickers.
        /// </summary>
        Task<IEnumerable<PersonDirectoryDto>> ListDirectoryByCompanyAsync();

        /// <summary>
        /// Bypass-access list of all employment rows (minimal shape) for
        /// cross-service reporting. Like ListDirectoryAsync, skips the per-caller
        /// visibility filter.
        /// </summary>
        Task<IEnumerable<EmploymentDirectoryDto>> ListEmploymentsAsync();

        /// <summary>
        /// Bypass-access per-person demographics (sex, DOB) for cross-service
        /// reporting. Like ListDirectoryAsync, skips the per-caller filter.
        /// </summary>
        Task<IEnumerable<PersonDemographicsDto>> ListDemographicsAsync();

        /// <summary>
        /// Returns the caller's own minimal person info (Id, NationalId,
        /// translations) based on the personId claim in the JWT.
        /// No section permission is required — every authenticated user can
        /// see themselves. Returns null if the JWT has no personId claim or
        /// the referenced person record is missing.
        /// </summary>
        Task<PersonDirectoryDto?> GetSelfAsync();

        /// <summary>
        /// Distinct list of UserIds that appear as Person.CreatedBy across the
        /// ENTIRE table — bypasses the per-user access filter (which the
        /// overridden ToListAsync applies). Powers the dashboard Highlights
        /// panel's "With Active User & Created Persons" row.
        /// </summary>
        Task<List<Guid>> GetDistinctCreatorIdsAsync();

        /// <summary>
        /// Resolve display names for a SPECIFIC set of person ids in one call.
        /// Bypasses the access filter (like Directory) and exposes only the
        /// name + nationalId. Used by other services (e.g. the Company
        /// stakeholder view) to resolve related-party / board-representative
        /// names without pulling the full directory.
        /// </summary>
        Task<List<PersonNameDto>> GetNamesByIdsAsync(IReadOnlyCollection<Guid> ids, short languageId = 12);

        /// <summary>
        /// Exact lookup of ONE person by national code across ALL companies, bypassing the
        /// per-caller access filter and the tenant filter. Matches the code and its
        /// leading-zero-stripped forms exactly (see NationalCode.Variants) and returns the
        /// canonical 10-digit form. Found = false on a miss; Duplicate = true if more than
        /// one row matches. An invalid code throws INVALID_NATIONAL_ID. Persian and
        /// Arabic-Indic digits are accepted.
        /// </summary>
        Task<PersonLookupResultDto> LookupByNationalCodeAsync(string? nationalCode, short languageId = 12);

        /// <summary>
        /// Creates a person with ONE translation and nothing else: no access rows, no
        /// company link. Every required fact comes from the caller and none is defaulted.
        /// Errors: INVALID_NATIONAL_ID, DUPLICATE_NATIONAL_ID, INVALID_LANGUAGE_ID,
        /// INVALID_DATE_OF_BIRTH, VALIDATION_ERROR.
        /// </summary>
        Task<PersonForCaseDto> CreateForCaseAsync(CreatePersonForCaseDto request);
    }
}
