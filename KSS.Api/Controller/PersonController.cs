using KSS.Api.Authorization;
using KSS.Dto;
using KSS.Helper.CustomAttribute;
using KSS.Entity;
using KSS.Service.IService;
using KSS.API.Controller;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KSS.Api.Controller
{
    [PermissionGroup("Information")]
    public class PersonController : BaseController<Person, PersonDto, PersonDto, PersonDto>
    {
        private readonly IPersonService _personService;

        public PersonController(IPersonService service) : base(service)
        {
            _personService = service;
        }

        /// <summary>GET /Api/Person/Count — scalar total persons. Powers the dashboard tile.</summary>
        [HttpGet]
        [SignedInAllowed("an unrestricted caller gets the estate total; anyone else their tenant-visible count")]
        public async Task<ActionResult<PersonCountDto>> Count([FromServices] ITenantVisibility tenant)
        {
            var total = await tenant.IsUnrestrictedAsync()
                ? await _personService.CountAsync()
                : (await tenant.VisiblePersonIdsAsync()).Count;
            return Ok(new PersonCountDto { Count = total });
        }

        /// <summary>
        /// GET /Api/Person/CreatorUserIds — distinct list of UserIds that
        /// appear as Person.CreatedBy. The dashboard frontend joins this list
        /// with access grants (Company) and the person→user map (Auth) to
        /// compute "companies with user-created persons". No names, no emails
        /// — UserIds only. Available to any authenticated user (PermissionFilter
        /// skips this action name).
        /// </summary>
        [HttpGet]
        [HasPermission("Person.Security.Read")]
        public async Task<ActionResult<PersonCreatorUserIdsDto>> CreatorUserIds()
        {
            // Call the dedicated bypass-access service method — using
            // _personService.ToListAsync() here would apply the per-user
            // visibility filter and return different counts per caller.
            var userIds = await _personService.GetDistinctCreatorIdsAsync();
            return Ok(new PersonCreatorUserIdsDto { UserIds = userIds });
        }

        [HttpPost]
        [AllowAnonymous] // the user middleware never challenges; the service token is enforced by [ServiceOnly]
        [ServiceOnly("auth")]
        public async Task<ActionResult<PersonDto>> AddWithTranslation([FromBody] CreatePersonWithTranslationDto request)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var result = await _personService.CreatePersonWithTranslationAsync(request);
            return Ok(result);
        }

        /// <summary>
        /// PUT /Api/Person/UpsertTranslations — writes a person's names. Requires
        /// Person.Information.Modify AND, like UpdateDto, Edit (level 2) on the person's
        /// Information section; otherwise 403 before anything is written.
        /// </summary>
        [HttpPut]
        [HasPermission("Person.Information.Modify")]
        public async Task<ActionResult> UpsertTranslations([FromBody] UpsertTranslationsDto dto, [FromServices] IAccessService accessService)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var raw = User.FindFirst("personId")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var callerId))
                return Forbid();
            var levels = await accessService.GetLevelsAsync(dto.PersonId, callerId);
            if (levels.Information < 2)
                return Forbid();

            await _personService.UpsertTranslationsAsync(dto);
            return NoContent();
        }

        /// <summary>
        /// GET /Api/Person/Directory — returns ALL persons with minimal info
        /// (Id, NationalId, translation names) for use as a directory picker.
        /// Bypasses the access filter on purpose; auth is still required.
        /// Profile details remain access-protected via the other endpoints.
        /// </summary>
        [HttpGet]
        [SignedInAllowed("the service limits it to TenantVisiblePersonIdsAsync")]
        public async Task<ActionResult<IEnumerable<PersonDirectoryDto>>> Directory()
        {
            var data = await _personService.ListDirectoryAsync();
            return Ok(data);
        }

        /// <summary>
        /// GET /Api/Person/DirectoryByCompany — minimal info for persons assigned
        /// to the caller's ACTIVE company (X-Company-Id). Empty when no company is
        /// selected or the caller isn't assigned to it. Used by Cash Advance pickers.
        /// </summary>
        [HttpGet]
        [SignedInAllowed("the service requires the caller to be a member of the active company")]
        public async Task<ActionResult<IEnumerable<PersonDirectoryDto>>> DirectoryByCompany()
        {
            var data = await _personService.ListDirectoryByCompanyAsync();
            return Ok(data);
        }

        /// <summary>
        /// GET /Api/Person/Employments — all employment rows (minimal: person,
        /// company, position, dates). Bypasses the per-caller access filter like
        /// Directory (action name not mapped in PermissionAuthorizationFilter);
        /// auth is still required. Used by the Members "personnel by position"
        /// report to aggregate brokerage personnel by their work-experience role.
        /// </summary>
        [HttpGet]
        [SignedInAllowed("the service limits it to TenantVisiblePersonIdsAsync")]
        public async Task<ActionResult<IEnumerable<EmploymentDirectoryDto>>> Employments()
        {
            var data = await _personService.ListEmploymentsAsync();
            return Ok(data);
        }

        /// <summary>
        /// GET /Api/Person/Demographics — per-person sex + date of birth. Bypasses
        /// the access filter like Directory; used by the Members brokerage-profile
        /// report for age/gender distributions.
        /// </summary>
        [HttpGet]
        [SignedInAllowed("the service limits it to TenantVisiblePersonIdsAsync")]
        public async Task<ActionResult<IEnumerable<PersonDemographicsDto>>> Demographics()
        {
            var data = await _personService.ListDemographicsAsync();
            return Ok(data);
        }

        /// <summary>
        /// GET /Api/Person/Me — returns the caller's own minimal person info
        /// (Id, NationalId, translations) based on the personId claim in the JWT.
        /// Skips the Person.Information.Read section gate (action name "Me"
        /// is not mapped in PermissionAuthorizationFilter), so a user with
        /// no roles can still load the data needed to render their own
        /// name + national code in the topbar.
        /// </summary>
        [HttpGet]
        [SignedInAllowed("self: the caller's own person")]
        public async Task<ActionResult<PersonDirectoryDto>> Me()
        {
            var data = await _personService.GetSelfAsync();
            if (data == null) return NotFound();
            return Ok(data);
        }

        /// <summary>
        /// POST /Api/Person/Names — resolve display names for a SPECIFIC set of
        /// person ids in one call. Body: { ids: [...], languageId }. Used by
        /// other services (e.g. the Company stakeholder view) to resolve
        /// related-party / board-representative names without pulling the full
        /// directory. Bypasses the section permission gate (action name not
        /// mapped in PermissionAuthorizationFilter) like Directory; auth is
        /// still required. The national ID is filled only for callers holding a
        /// case permission (NationalIdDisclosure); everyone else gets it empty.
        /// </summary>
        [HttpPost]
        [SignedInAllowed("names for given ids; the national ID only with a case permission (NationalIdDisclosure)")]
        public async Task<ActionResult<IEnumerable<PersonNameDto>>> Names([FromBody] PersonNamesRequestDto request)
        {
            var data = await _personService.GetNamesByIdsAsync(request.Ids, request.LanguageId);
            return Ok(data);
        }

        /// <summary>
        /// POST /Api/Person/LookupByNationalCode — exact lookup of ONE person by national
        /// code across all companies, for filing a case. Body: { nationalCode, languageId? }.
        /// Reply: { found, person } with the person shape, or found:false and person:null on
        /// a miss (200, not 404, which a caller could not tell apart from a missing route).
        /// 409 DUPLICATE_NATIONAL_ID if more than one person holds the code.
        /// Gated by the case-modify permission alone: the action name is not in
        /// PermissionAuthorizationFilter's map, so the Information section gate does not
        /// apply on top.
        /// </summary>
        [HttpPost]
        [HasPermission("CustomerRisk.Case.Modify")]
        public async Task<ActionResult<PersonLookupResultDto>> LookupByNationalCode([FromBody] PersonLookupRequestDto request)
        {
            var result = await _personService.LookupByNationalCodeAsync(request.NationalCode, request.LanguageId ?? 12);
            if (result.Duplicate)
                return Conflict(new { message = "DUPLICATE_NATIONAL_ID" });
            return Ok(result);
        }

        /// <summary>
        /// POST /Api/Person/CreateForCase — creates a person for a case: the Person row and
        /// ONE translation in the given language, nothing else (no access rows, no company
        /// link, so no active company is required and the action is deliberately absent from
        /// RequireActiveCompanyFilter's write set). Body: { nationalCode, firstName,
        /// lastName, fatherName?, dateOfBirth, sexId, languageId (10 or 12) }. Every field
        /// but fatherName is required and none is defaulted. Reply: the person shape.
        /// Gated by the case-modify permission alone, as LookupByNationalCode.
        /// </summary>
        [HttpPost]
        [HasPermission("CustomerRisk.Case.Modify")]
        public async Task<ActionResult<PersonForCaseDto>> CreateForCase([FromBody] CreatePersonForCaseDto request)
        {
            var person = await _personService.CreateForCaseAsync(request);
            return Ok(person);
        }
    }
}
