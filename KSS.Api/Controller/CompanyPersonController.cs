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
        public async Task<ActionResult<CompanyPersonViewDto>> Assign([FromBody] CompanyPersonInsertDto dto)
        {
            var result = await _service.AssignAsync(dto, GetCallerPersonId());
            return Ok(result);
        }

        /// <summary>POST /Api/CompanyPerson/Unassign/{companyId}/{personId} — remove a person from a company.</summary>
        [HttpPost("{companyId}/{personId}")]
        [HasPermission("Person.Information.Modify")]
        public async Task<ActionResult> Unassign(Guid companyId, Guid personId)
        {
            await _service.UnassignAsync(companyId, personId);
            return NoContent();
        }

        /// <summary>GET /Api/CompanyPerson/PersonsByCompany/{companyId} — person ids assigned to a company.</summary>
        [HttpGet("{companyId}")]
        public async Task<ActionResult<List<Guid>>> PersonsByCompany(Guid companyId)
        {
            return Ok(await _service.ListPersonIdsByCompanyAsync(companyId));
        }

        /// <summary>GET /Api/CompanyPerson/CompaniesByPerson/{personId} — company ids a person is assigned to.</summary>
        [HttpGet("{personId}")]
        public async Task<ActionResult<List<Guid>>> CompaniesByPerson(Guid personId)
        {
            return Ok(await _service.ListCompanyIdsByPersonAsync(personId));
        }

        /// <summary>GET /Api/CompanyPerson/MyCompanies — company ids the current user (person) is assigned to.</summary>
        [HttpGet]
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
