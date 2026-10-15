using System.Reflection;
using System.Security.Claims;
using KSS.Api.Asset;
using KSS.Api.Controller;
using KSS.Api.ServiceExtention;
using KSS.Helper.Authorization;
using KSS.Helper.CustomAttribute;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// The two case routes (LookupByNationalCode, CreateForCase) are gated by exactly one
    /// permission and nothing else. These tests run in-process: no server, no database, no
    /// token. They read the attribute off the real action and evaluate it through the
    /// provider and handler that the application's own registration method wires up.
    /// </summary>
    public class CaseRouteAuthorizationTests
    {
        private const string CaseModify = "CustomerRisk.Case.Modify";
        private static readonly string[] CaseActions = { "LookupByNationalCode", "CreateForCase" };

        public static IEnumerable<object[]> Actions => CaseActions.Select(a => new object[] { a });

        private static MethodInfo Action(string name) =>
            typeof(PersonController).GetMethod(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException("No action named " + name);

        private static HasPermissionAttribute Gate(string action)
        {
            var gates = Action(action).GetCustomAttributes<HasPermissionAttribute>(inherit: true).ToList();
            Assert.Single(gates);
            return gates[0];
        }

        // ── The attribute is present, exact, and the only extra gate ─────────────

        [Theory]
        [MemberData(nameof(Actions))]
        public void Case_action_requires_exactly_the_case_modify_permission(string action)
        {
            Assert.Equal(HasPermissionAttribute.PolicyPrefix + CaseModify, Gate(action).Policy);
            Assert.NotNull(Action(action).GetCustomAttribute<HttpPostAttribute>());
            Assert.Null(Action(action).GetCustomAttribute<AllowAnonymousAttribute>());
        }

        [Theory]
        [MemberData(nameof(Actions))]
        public void Case_action_is_not_mapped_by_the_Information_section_filter(string action)
        {
            // If it were, PermissionAuthorizationFilter would ALSO demand
            // Person.Information.<op>, which case users do not hold.
            var map = (IDictionary<string, string>)typeof(PermissionAuthorizationFilter)
                .GetField("ActionToOperation", BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null)!;

            Assert.True(map.ContainsKey("Find"), "control: the map was read");
            Assert.False(map.ContainsKey(action));
        }

        [Theory]
        [MemberData(nameof(Actions))]
        public void Case_action_is_not_in_the_active_company_write_set(string action)
        {
            // Neither route links the person to a company, so no active company is required.
            var writes = (ISet<string>)typeof(RequireActiveCompanyFilter)
                .GetField("WriteActions", BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null)!;

            Assert.True(writes.Contains("AddWithTranslation"), "control: the set was read");
            Assert.False(writes.Contains(action));
        }

        // ── The gate evaluates through the app's own registration ─────────────────

        private static ServiceProvider AppAuthorization()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization();
            // The application's own registration method, not a copy of what it registers.
            services.AddBaseServiceExtention(new ConfigurationBuilder().Build());
            return services.BuildServiceProvider();
        }

        private static async Task<bool> Allowed(string action, ClaimsPrincipal user)
        {
            using var sp = AppAuthorization();
            var provider = sp.GetRequiredService<IAuthorizationPolicyProvider>();
            var policy = await provider.GetPolicyAsync(Gate(action).Policy!);
            Assert.NotNull(policy);
            var result = await sp.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, policy!);
            return result.Succeeded;
        }

        private static ClaimsPrincipal User(bool authenticated, params string[] permissions) =>
            new(new ClaimsIdentity(
                permissions.Select(p => new Claim("permission", p)),
                authenticated ? "Bearer" : null));

        [Fact]
        public void The_registration_method_wires_the_permission_provider_and_handler()
        {
            using var sp = AppAuthorization();
            Assert.IsType<PermissionPolicyProvider>(sp.GetRequiredService<IAuthorizationPolicyProvider>());
            Assert.Contains(sp.GetServices<IAuthorizationHandler>(), h => h is PermissionAuthorizationHandler);
        }

        [Theory]
        [MemberData(nameof(Actions))]
        public async Task Refused_without_the_claim(string action)
        {
            Assert.False(await Allowed(action, User(authenticated: true)));
            Assert.False(await Allowed(action, User(authenticated: true, "Person.Information.Modify")));
            Assert.False(await Allowed(action, User(authenticated: true, "customerrisk.case.modify")));
            Assert.False(await Allowed(action, User(authenticated: false, CaseModify)));
        }

        [Theory]
        [MemberData(nameof(Actions))]
        public async Task Allowed_with_the_claim(string action)
        {
            Assert.True(await Allowed(action, User(authenticated: true, CaseModify)));
            Assert.True(await Allowed(action, User(authenticated: true, "Person.Information.Read", CaseModify)));
        }
    }
}
