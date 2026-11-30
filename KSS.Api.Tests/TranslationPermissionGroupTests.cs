using System.Reflection;
using System.Security.Claims;
using KSS.Api.Controller;
using KSS.API.Controller;
using KSS.Api.ServiceExtention;
using KSS.Helper.Authorization;
using KSS.Helper.CustomAttribute;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// The name and address translation controllers carry the Information permission group,
    /// so every inherited action is checked by the real PermissionAuthorizationFilter:
    /// the six reads need Person.Information.Read, the eight writes need
    /// Person.Information.Modify. AddressController, grouped the same way before this
    /// change, is the control.
    /// </summary>
    public class TranslationPermissionGroupTests
    {
        private const string Read = "Person.Information.Read";
        private const string Modify = "Person.Information.Modify";

        private static readonly string[] ReadActions =
            { "Find", "Single", "ToListAll", "ToList", "ToListByFilter", "ToListDto" };
        private static readonly string[] ModifyActions =
            { "Add", "AddDto", "AddRange", "Update", "UpdateDto", "UpdateRange", "Remove", "RemoveRange" };

        private static readonly Type[] Controllers =
            { typeof(TranslationController), typeof(AddressTranslationController), typeof(AddressController) };

        public static IEnumerable<object[]> ControllerTypes => Controllers.Select(c => new object[] { c });

        // MVC drops the Async suffix from action names by default; nothing in KSS.Api changes that.
        private static string ActionName(MethodInfo m) =>
            m.Name.EndsWith("Async", StringComparison.Ordinal) ? m.Name[..^"Async".Length] : m.Name;

        private static List<MethodInfo> Actions(Type controller) =>
            controller.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any())
                .ToList();

        [Theory]
        [MemberData(nameof(ControllerTypes))]
        public void The_controller_is_in_the_Information_group(Type controller)
        {
            Assert.Equal("Information", controller.GetCustomAttribute<PermissionGroupAttribute>()?.Group);
        }

        [Theory]
        [MemberData(nameof(ControllerTypes))]
        public void It_has_exactly_the_fourteen_base_actions(Type controller)
        {
            var names = Actions(controller).Select(ActionName).OrderBy(n => n).ToList();
            Assert.Equal(ReadActions.Concat(ModifyActions).OrderBy(n => n).ToList(), names);
        }

        private static ServiceProvider AppAuthorization()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddAuthorization();
            services.AddBaseServiceExtention(new ConfigurationBuilder().Build());
            return services.BuildServiceProvider();
        }

        private static async Task<bool> FilterAllows(Type controller, MethodInfo action, ClaimsPrincipal user)
        {
            using var sp = AppAuthorization();
            var filter = new PermissionAuthorizationFilter(sp.GetRequiredService<IAuthorizationService>());
            var descriptor = new ControllerActionDescriptor
            {
                ActionName = ActionName(action),
                ControllerName = controller.Name[..^"Controller".Length],
                ControllerTypeInfo = controller.GetTypeInfo(),
                MethodInfo = action,
            };
            var http = new DefaultHttpContext { User = user, RequestServices = sp };
            var context = new AuthorizationFilterContext(
                new ActionContext(http, new RouteData(), descriptor), new List<IFilterMetadata>());

            await filter.OnAuthorizationAsync(context);

            if (context.Result == null) return true;
            Assert.IsType<ForbidResult>(context.Result);
            return false;
        }

        private static ClaimsPrincipal User(params string[] permissions) =>
            Fakes.User(true, Guid.NewGuid(), null, permissions);

        [Theory]
        [MemberData(nameof(ControllerTypes))]
        public async Task Every_action_is_refused_without_the_permission(Type controller)
        {
            foreach (var action in Actions(controller))
            {
                Assert.False(await FilterAllows(controller, action, User()), ActionName(action));
                Assert.False(await FilterAllows(controller, action, User("CustomerRisk.Case.Read")), ActionName(action));
                Assert.False(await FilterAllows(controller, action, User("person.information.read", "person.information.modify")), ActionName(action));
            }
        }

        [Theory]
        [MemberData(nameof(ControllerTypes))]
        public async Task Reads_need_Read_and_writes_need_Modify(Type controller)
        {
            foreach (var action in Actions(controller))
            {
                var name = ActionName(action);
                var isRead = ReadActions.Contains(name);
                Assert.Equal(isRead, await FilterAllows(controller, action, User(Read)));
                Assert.Equal(!isRead, await FilterAllows(controller, action, User(Modify)));
                Assert.True(await FilterAllows(controller, action, User(Read, Modify)), name);
            }
        }
    }
}
