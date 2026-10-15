using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using KSS.Service.IService;

namespace KSS.Api.Asset
{
    /// <summary>
    /// Denies any PERSON WRITE (create/update/delete of a person or its sub-entities)
    /// unless the authenticated caller has an active company (X-Company-Id) that they
    /// actually belong to. The company is verified SERVER-SIDE against CompanyPerson,
    /// so a missing or spoofed cookie can never write person data — no tenant-less
    /// (orphan) rows, no cross-tenant writes.
    ///
    /// Design notes:
    ///   • Gated by ACTION NAME, not HTTP method — KSS uses POST for reads too
    ///     (Find / ToListByFilter / ToListDto), so a method-based guard would wrongly
    ///     block reads. Reads are left untouched (they already tenant-scope in the
    ///     service layer).
    ///   • Service-to-service calls (no personId claim — e.g. Auth self-registration)
    ///     are exempt so signup / integrations keep working.
    ///   • Applied class-wide on BaseController, so it covers every derived controller's
    ///     writes plus PersonController's custom AddWithTranslation / UpsertTranslations.
    /// </summary>
    public class RequireActiveCompanyFilter : IAsyncActionFilter
    {
        // Write action names (mirror PermissionAuthorizationFilter's "Modify" set,
        // plus the person-specific custom writes). Reads are intentionally absent.
        private static readonly HashSet<string> WriteActions = new(StringComparer.OrdinalIgnoreCase)
        {
            "Add", "AddAsync", "AddDto", "AddDtoAsync", "AddRange", "AddRangeAsync",
            "Update", "UpdateDto", "UpdateRange",
            "Remove", "RemoveRange",
            "AddWithTranslation", "UpsertTranslations",
        };

        private readonly ICurrentCompany _currentCompany;
        private readonly ICompanyPersonService _companyPersonService;

        public RequireActiveCompanyFilter(ICurrentCompany currentCompany, ICompanyPersonService companyPersonService)
        {
            _currentCompany = currentCompany;
            _companyPersonService = companyPersonService;
        }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var actionName = (context.ActionDescriptor as ControllerActionDescriptor)?.ActionName ?? string.Empty;

            // Not a write → nothing to guard.
            if (!WriteActions.Contains(actionName))
            {
                await next();
                return;
            }

            // Service-to-service (no personId claim — e.g. Auth self-registration) → exempt.
            var callerId = GetCallerPersonId(context.HttpContext.User);
            if (callerId is null)
            {
                await next();
                return;
            }

            // Backend-authoritative check: an active company the caller actually belongs to.
            if (_currentCompany.CompanyId is not Guid companyId
                || !await _companyPersonService.IsAssignedAsync(companyId, callerId.Value))
            {
                // Clean 400 code (frontend maps it via i18n). Short-circuit — the action
                // never runs, so nothing is written to the database.
                context.Result = new ObjectResult(new { message = "NO_ACTIVE_COMPANY" }) { StatusCode = 400 };
                return;
            }

            await next();
        }

        private static Guid? GetCallerPersonId(ClaimsPrincipal? user)
        {
            if (user?.Identity?.IsAuthenticated != true) return null;
            var raw = user.FindFirst("personId")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return Guid.TryParse(raw, out var id) ? id : (Guid?)null;
        }
    }
}
