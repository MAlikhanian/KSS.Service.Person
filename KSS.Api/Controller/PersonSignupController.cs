using KSS.Dto;
using KSS.Service.IService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KSS.Api.Controller
{
    /// <summary>
    /// The two sign-up routes the Auth service calls, under /Api/Person/. Anonymous like
    /// AddWithTranslation, and protected the same way: they are not reachable from outside the
    /// cluster. Kept out of PersonController so its permission and active-company filters,
    /// which are for signed-in users, never apply to a service-to-service call.
    /// </summary>
    [ApiController]
    [Route("Api/Person/[action]")]
    public class PersonSignupController : ControllerBase
    {
        private readonly ISignupPersonService _service;

        public PersonSignupController(ISignupPersonService service)
        {
            _service = service;
        }

        /// <summary>POST /Api/Person/ResolveForSignup — read only: link to an existing person or create one.</summary>
        [HttpPost]
        [AllowAnonymous]
        public async Task<ActionResult<ResolveForSignupResultDto>> ResolveForSignup([FromBody] ResolveForSignupRequestDto request)
        {
            return Ok(await _service.ResolveAsync(request));
        }

        /// <summary>POST /Api/Person/FillPlaceholderDob — replaces the placeholder birth date, once.</summary>
        [HttpPost]
        [AllowAnonymous]
        public async Task<ActionResult<FillPlaceholderDobResultDto>> FillPlaceholderDob([FromBody] FillPlaceholderDobRequestDto request)
        {
            var result = await _service.FillPlaceholderDobAsync(request);
            return result == null ? NotFound(new { message = "PERSON_NOT_FOUND" }) : Ok(result);
        }
    }
}
