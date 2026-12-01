using KSS.Api.Authorization;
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
        [ServiceOnly("auth")]
        public async Task<ActionResult<ResolveForSignupResultDto>> ResolveForSignup([FromBody] ResolveForSignupRequestDto request)
        {
            return Ok(await _service.ResolveAsync(request));
        }

        /// <summary>
        /// Off until a real caller is named: the route has none, so it refuses every caller with
        /// 403 before doing any work. The method and its service stay in place.
        /// </summary>
        private static readonly bool FillPlaceholderDobEnabled = false;

        /// <summary>POST /Api/Person/FillPlaceholderDob — replaces the placeholder birth date, once. Currently disabled.</summary>
        [HttpPost]
        [AllowAnonymous]
        [ServiceOnly(ServiceOnlyAttribute.NoCaller)]
        public async Task<ActionResult<FillPlaceholderDobResultDto>> FillPlaceholderDob([FromBody] FillPlaceholderDobRequestDto request)
        {
            if (!FillPlaceholderDobEnabled)
                return StatusCode(StatusCodes.Status403Forbidden, new { message = "ROUTE_DISABLED" });

            var result = await _service.FillPlaceholderDobAsync(request);
            return result == null ? NotFound(new { message = "PERSON_NOT_FOUND" }) : Ok(result);
        }
    }
}
