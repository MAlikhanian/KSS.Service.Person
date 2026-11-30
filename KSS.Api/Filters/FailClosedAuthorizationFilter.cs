using System.Reflection;
using System.Security.Claims;
using KSS.Api.Authorization;
using KSS.Helper.CustomAttribute;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace KSS.Api.Filters
{
    /// <summary>
    /// Fail-closed authorization for Person: an action runs only if it is explicitly allowed.
    /// Allowed means one of: [AllowAnonymous]; [ServiceOnly] with the matching service claim;
    /// [SignedInAllowed] or [OwnTenant]; an explicit [HasPermission]; a [CodeTable] controller's
    /// standard read (anyone signed in) or write (SuperAdmin); or a [PermissionGroup] controller's
    /// action that the permission filter maps to Read or Modify (that filter then enforces the
    /// permission). Everything else is refused with 403 and logged by controller and action name.
    /// </summary>
    public sealed class FailClosedAuthorizationFilter : IAsyncAuthorizationFilter
    {
        public const string SuperAdminRole = "SuperAdmin";

        /// <summary>
        /// The standard action names and their operation. Mirrors the permission filter's map
        /// (a unit test asserts the two are identical), so a mapped action is exactly one that
        /// the permission filter enforces.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> StandardOperations =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Find", "Read" }, { "FindAsync", "Read" },
                { "Single", "Read" }, { "SingleAsync", "Read" },
                { "ToListAll", "Read" }, { "ToListAllAsync", "Read" },
                { "ToList", "Read" }, { "ToListAsync", "Read" },
                { "ToListByFilter", "Read" }, { "ToListByFilterAsync", "Read" },
                { "ToListDto", "Read" }, { "ToListDtoAsync", "Read" },
                { "Add", "Modify" }, { "AddAsync", "Modify" },
                { "AddDto", "Modify" }, { "AddDtoAsync", "Modify" },
                { "AddRange", "Modify" }, { "AddRangeAsync", "Modify" },
                { "Update", "Modify" },
                { "UpdateDto", "Modify" },
                { "UpdateRange", "Modify" },
                { "Remove", "Modify" },
                { "RemoveRange", "Modify" },
            };

        public enum Rule { Anonymous, Service, SignedIn, ExplicitPermission, CodeTableRead, CodeTableWrite, PermissionGroup, Unmarked }

        private readonly ILogger<FailClosedAuthorizationFilter> _logger;

        public FailClosedAuthorizationFilter(ILogger<FailClosedAuthorizationFilter> logger) => _logger = logger;

        public Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            if (context.ActionDescriptor is not ControllerActionDescriptor action) return Task.CompletedTask;

            var rule = Classify(action.ControllerTypeInfo, action.MethodInfo, action.ActionName);
            if (!IsAllowed(rule, action.ControllerTypeInfo, action.MethodInfo, context.HttpContext.User))
            {
                _logger.LogWarning("FailClosed deny {Controller}.{Action} rule={Rule}",
                    action.ControllerName, action.ActionName, rule);
                context.Result = new ForbidResult();
            }
            return Task.CompletedTask;
        }

        /// <summary>Which allow-list rule covers the action, from its attributes alone. Pure, for the reflection test.</summary>
        public static Rule Classify(Type controller, MethodInfo method, string actionName)
        {
            if (Has<AllowAnonymousAttribute>(controller, method)) return Rule.Anonymous;
            if (Has<ServiceOnlyAttribute>(controller, method)) return Rule.Service;
            if (Has<SignedInAllowedAttribute>(controller, method) || Has<OwnTenantAttribute>(controller, method)) return Rule.SignedIn;
            if (method.GetCustomAttributes<HasPermissionAttribute>(inherit: true).Any()) return Rule.ExplicitPermission;

            StandardOperations.TryGetValue(actionName, out var operation);
            if (controller.GetCustomAttribute<CodeTableAttribute>(inherit: true) != null)
                return operation switch { "Read" => Rule.CodeTableRead, "Modify" => Rule.CodeTableWrite, _ => Rule.Unmarked };
            if (controller.GetCustomAttribute<PermissionGroupAttribute>(inherit: true) != null && operation != null)
                return Rule.PermissionGroup;

            return Rule.Unmarked;
        }

        public static bool IsAllowed(Rule rule, Type controller, MethodInfo method, ClaimsPrincipal user) => rule switch
        {
            Rule.Anonymous or Rule.SignedIn or Rule.ExplicitPermission or Rule.CodeTableRead or Rule.PermissionGroup => true,
            Rule.CodeTableWrite => user.IsInRole(SuperAdminRole),
            Rule.Service => user.HasClaim(ServiceOnlyAttribute.ClaimType,
                (method.GetCustomAttribute<ServiceOnlyAttribute>(true) ?? controller.GetCustomAttribute<ServiceOnlyAttribute>(true))!.Service),
            _ => false,
        };

        private static bool Has<TAttribute>(Type controller, MethodInfo method) where TAttribute : Attribute =>
            method.GetCustomAttribute<TAttribute>(inherit: true) != null
            || controller.GetCustomAttribute<TAttribute>(inherit: true) != null;
    }
}
