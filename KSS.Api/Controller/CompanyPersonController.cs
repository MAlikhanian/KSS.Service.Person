using KSS.Api.Authorization;
using System.Security.Claims;
using KSS.Dto;
using KSS.Helper;
using KSS.Helper.Authorization;
using KSS.Helper.CustomAttribute;
using KSS.Service.IService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KSS.Api.Controller
{
    [ApiController]
    [Route("Api/[controller]/[action]")]
    [Authorize]
    [ServiceFilter(typeof(PermissionAuthorizationFilter))]
    [PermissionGroup("CompanyPerson")]
    public class CompanyPersonController : ControllerBase
    {
        private readonly ICompanyPersonService _service;

        public CompanyPersonController(ICompanyPersonService service)
        {
            _service = service;
        }

        /// <summary>POST /Api/CompanyPerson/Assign — assign a person to a company.</summary>
        [HttpPost]
        [HasPermission("Person.Information.Modify")]
        [OwnTenant("the caller must be an active member of the target company, or SuperAdmin")]
        public async Task<ActionResult<CompanyPersonViewDto>> Assign([FromBody] CompanyPersonInsertDto dto, [FromServices] ICompanyManagementGuard guard)
        {
            // Checked before any read or write: membership of a company is granted only by its own members.
            if (!await guard.CanManageAsync(dto.CompanyId))
                return Forbid();
            var result = await _service.AssignAsync(dto, GetCallerPersonId());
            return Ok(result);
        }

        /// <summary>POST /Api/CompanyPerson/Unassign/{companyId}/{personId} — remove a person from a company.</summary>
        [HttpPost("{companyId}/{personId}")]
        [HasPermission("Person.Information.Modify")]
        [OwnTenant("the caller must be an active member of the target company, or SuperAdmin, or be leaving it")]
        public async Task<ActionResult> Unassign(Guid companyId, Guid personId, [FromServices] ICompanyManagementGuard guard)
        {
            if (personId != GetCallerPersonId() && !await guard.CanManageAsync(companyId))
                return Forbid();
            await _service.UnassignAsync(companyId, personId);
            return NoContent();
        }

        /// <summary>
        /// GET /Api/CompanyPerson/PersonsByCompany/{companyId} — person ids assigned to a company.
        /// Only for a member of that company or a caller with a global RoleAccess grant; 403 otherwise.
        /// </summary>
        [HttpGet("{companyId}")]
        [OwnTenant("member of the company, or a global RoleAccess grant (CompanyMembersReadGuard)")]
        public async Task<ActionResult<List<Guid>>> PersonsByCompany(Guid companyId, [FromServices] ICompanyMembersReadGuard guard)
        {
            if (!await guard.CanListMembersAsync(companyId))
                return Forbid();
            return Ok(await _service.ListPersonIdsByCompanyAsync(companyId));
        }

        /// <summary>
        /// GET /Api/CompanyPerson/CompaniesByPerson/{personId} — company ids a person is assigned to.
        /// Only for the person themself, a person the caller can see by tenancy, or an unrestricted caller.
        /// </summary>
        [HttpGet("{personId}")]
        [OwnTenant("self, or a person visible to the caller by tenancy")]
        public async Task<ActionResult<List<Guid>>> CompaniesByPerson(Guid personId, [FromServices] ITenantVisibility tenant)
        {
            if (!await tenant.CanSeeAsync(personId))
                return Forbid();
            return Ok(await _service.ListCompanyIdsByPersonAsync(personId));
        }

        /// <summary>GET /Api/CompanyPerson/MyCompanies — company ids the current user (person) is assigned to.</summary>
        [HttpGet]
        [SignedInAllowed("self: the caller's own companies")]
        public async Task<ActionResult<List<Guid>>> MyCompanies()
        {
            return Ok(await _service.ListCompanyIdsByPersonAsync(GetCallerPersonId()));
        }

        private Guid GetCallerPersonId()
        {
            var raw = User.FindFirstValue("personId") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(raw) || !Guid.TryParse(raw, out var personId))
                throw new BusinessRuleException("Caller PersonId not found on the JWT.");
            return personId;
        }
    }
}
