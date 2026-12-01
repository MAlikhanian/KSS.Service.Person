using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using AutoMapper;
using KSS.Api.Authorization;
using KSS.Api.Controller;
using KSS.Api.Filters;
using KSS.Dto;
using KSS.Entity;
using KSS.Helper.Authorization;
using KSS.Helper.Model;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using KSS.Service.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Rule = KSS.Api.Filters.FailClosedAuthorizationFilter.Rule;

namespace KSS.Api.Tests
{
    /// <summary>
    /// Fail-closed authorization: every Person action is mapped or explicitly marked, an unmarked
    /// one is refused, and the tenancy rules behind the marks hold. In-process, no database.
    /// </summary>
    public class FailClosedAuthorizationTests
    {
        // ── The reflection gate: every action is covered ─────────────────────────

        public static IEnumerable<(Type Controller, MethodInfo Method, string Action)> AllActions()
        {
            var controllers = typeof(PersonController).Assembly.GetTypes()
                .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract && !t.ContainsGenericParameters && t.IsPublic);
            foreach (var c in controllers)
                // Every public instance method MVC would treat as an action: under the controller-level
                // route template a method needs no [Http*] attribute to be reachable.
                foreach (var m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                             .Where(m => !m.IsSpecialName
                                      && m.DeclaringType != typeof(ControllerBase)
                                      && m.DeclaringType != typeof(object)
                                      && m.GetCustomAttribute<NonActionAttribute>(true) == null))
                    yield return (c, m, m.Name.EndsWith("Async") ? m.Name[..^5] : m.Name);
        }

        [Fact]
        public void Every_action_is_mapped_or_marked()
        {
            var all = AllActions().ToList();
            Assert.True(all.Count > 100, $"control: the scan found the actions ({all.Count})");

            var unmarked = all.Where(a => FailClosedAuthorizationFilter.Classify(a.Controller, a.Method, a.Action) == Rule.Unmarked)
                .Select(a => $"{a.Controller.Name}.{a.Action}")
                .ToList();
            Assert.True(unmarked.Count == 0, "Unmarked actions: " + string.Join(", ", unmarked));
        }

        [Fact]
        public void Control_a_new_unmarked_action_is_caught()
        {
            var m = typeof(UnmarkedController).GetMethod(nameof(UnmarkedController.Leak))!;
            Assert.Equal(Rule.Unmarked, FailClosedAuthorizationFilter.Classify(typeof(UnmarkedController), m, "Leak"));
            Assert.False(FailClosedAuthorizationFilter.IsAllowed(Rule.Unmarked, typeof(UnmarkedController), m, User(roles: "SuperAdmin")));
        }

        [Fact]
        public void The_standard_operations_mirror_the_permission_filter_exactly()
        {
            var helperMap = (IDictionary<string, string>)typeof(PermissionAuthorizationFilter)
                .GetField("ActionToOperation", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            Assert.Equal(helperMap.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase),
                FailClosedAuthorizationFilter.StandardOperations.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase));
        }

        [Theory]
        [InlineData(typeof(PersonController), "AddWithTranslation", "auth")]
        [InlineData(typeof(PersonSignupController), "ResolveForSignup", "auth")]
        [InlineData(typeof(PersonSignupController), "FillPlaceholderDob", ServiceOnlyAttribute.NoCaller)]
        public void The_signup_routes_are_service_only_and_keep_AllowAnonymous_for_the_user_middleware(Type controller, string action, string service)
        {
            // Reachability without a token while service tokens are off, and the full refusal matrix
            // once on, are proven through the real Startup in StartupServiceAuthTests.
            var m = controller.GetMethod(action)!;
            Assert.Equal(Rule.Service, FailClosedAuthorizationFilter.Classify(controller, m, action));
            Assert.Equal(service, m.GetCustomAttribute<ServiceOnlyAttribute>()!.Service);
            Assert.NotNull(m.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>());
        }

        [Theory]
        [InlineData(typeof(PersonController), "Directory", Rule.SignedIn)]
        [InlineData(typeof(PersonController), "UpsertTranslations", Rule.ExplicitPermission)]
        [InlineData(typeof(PersonController), "CreatorUserIds", Rule.ExplicitPermission)]
        [InlineData(typeof(RoleAccessController), "All", Rule.ExplicitPermission)]
        [InlineData(typeof(AccessController), "Grant", Rule.SignedIn)]
        [InlineData(typeof(CompanyPersonController), "Assign", Rule.SignedIn)]
        [InlineData(typeof(TranslationController), "ToListAll", Rule.PermissionGroup)]
        [InlineData(typeof(EducationDocumentController), "ToListAll", Rule.PermissionGroup)]
        [InlineData(typeof(SexTranslationController), "ToListAll", Rule.CodeTableRead)]
        [InlineData(typeof(SexTranslationController), "AddDto", Rule.CodeTableWrite)]
        public void Each_action_gets_its_planned_rule(Type controller, string action, Rule expected)
        {
            var m = controller.GetMethods().First(x => x.Name == action || x.Name == action + "Async");
            Assert.Equal(expected, FailClosedAuthorizationFilter.Classify(controller, m, action));
        }

        [Fact]
        public void The_permission_guards_name_the_planned_permission()
        {
            static string Policy(Type c, string a) => c.GetMethod(a)!.GetCustomAttribute<KSS.Helper.CustomAttribute.HasPermissionAttribute>()!.Policy!;
            Assert.Equal("Permission_Person.Security.Read", Policy(typeof(RoleAccessController), "All"));
            Assert.Equal("Permission_Person.Security.Read", Policy(typeof(PersonController), "CreatorUserIds"));
        }

        // ── Code tables: read for anyone signed in, write SuperAdmin only ────────

        [Fact]
        public void Code_table_write_needs_SuperAdmin()
        {
            var m = typeof(SexTranslationController).GetMethods().First(x => x.Name == "AddDtoAsync");
            Assert.False(FailClosedAuthorizationFilter.IsAllowed(Rule.CodeTableWrite, typeof(SexTranslationController), m, User()));
            Assert.False(FailClosedAuthorizationFilter.IsAllowed(Rule.CodeTableWrite, typeof(SexTranslationController), m, User(roles: "User")));
            Assert.True(FailClosedAuthorizationFilter.IsAllowed(Rule.CodeTableWrite, typeof(SexTranslationController), m, User(roles: "SuperAdmin")));
            Assert.True(FailClosedAuthorizationFilter.IsAllowed(Rule.CodeTableRead, typeof(SexTranslationController), m, User()));
        }

        // ── The filter itself: 403 on an unmarked action, nothing on a marked one ─

        [Fact]
        public async Task Filter_refuses_an_unmarked_action_and_passes_a_marked_one()
        {
            var filter = new FailClosedAuthorizationFilter(NullLogger<FailClosedAuthorizationFilter>.Instance);

            var denied = Context(typeof(UnmarkedController), nameof(UnmarkedController.Leak), User());
            await filter.OnAuthorizationAsync(denied);
            Assert.IsType<ForbidResult>(denied.Result);

            var allowed = Context(typeof(UnmarkedController), nameof(UnmarkedController.Marked), User());
            await filter.OnAuthorizationAsync(allowed);
            Assert.Null(allowed.Result);
        }

        // ── Tenant visibility and the company-management check ───────────────────

        private static readonly Guid CompanyA = Guid.Parse("00000000-0000-0000-0000-e0e00000000a");
        private static readonly Guid CompanyB = Guid.Parse("00000000-0000-0000-0000-e0e00000000b");
        private static readonly Guid Caller = Guid.Parse("00000000-0000-0000-0000-e0e0000000c0");
        private static readonly Guid InA = Guid.Parse("00000000-0000-0000-0000-e0e0000000a1");
        private static readonly Guid InB = Guid.Parse("00000000-0000-0000-0000-e0e0000000b1");

        [Fact]
        public async Task A_member_of_A_manages_A_and_not_B()
        {
            var t = Tenant(User(personId: Caller));
            Assert.True(await t.CanManageAsync(CompanyA));
            Assert.False(await t.CanManageAsync(CompanyB));
        }

        [Fact]
        public async Task SuperAdmin_manages_any_company_and_a_caller_without_person_id_none()
        {
            Assert.True(await Tenant(User(personId: Caller, roles: "SuperAdmin")).CanManageAsync(CompanyB));
            Assert.False(await Tenant(User()).CanManageAsync(CompanyA));
        }

        [Fact]
        public async Task Visibility_is_self_plus_own_companies_members()
        {
            var t = Tenant(User(personId: Caller));
            Assert.True(await t.CanSeeAsync(Caller));
            Assert.True(await t.CanSeeAsync(InA));
            Assert.False(await t.CanSeeAsync(InB));
        }

        [Fact]
        public async Task A_user_in_no_company_sees_only_self()
        {
            var loner = Guid.NewGuid();
            var t = Tenant(User(personId: loner));
            Assert.Equal(new HashSet<Guid> { loner }, await t.VisiblePersonIdsAsync());
            Assert.False(await t.CanManageAsync(CompanyA));
        }

        [Fact]
        public async Task A_global_RoleAccess_grant_is_unrestricted()
        {
            var role = Guid.NewGuid();
            var t = Tenant(User(personId: Guid.NewGuid(), roleIds: role), globalRoles: new[] { role });
            Assert.True(await t.IsUnrestrictedAsync());
            Assert.True(await t.CanSeeAsync(InB));
        }

        // ── Read scopes: Translation and documents through their parent ─────────

        [Fact]
        public async Task Translation_reads_are_limited_to_the_callers_tenant()
        {
            var rows = new List<Translation> { new() { PersonId = InA, FirstName = "a" }, new() { PersonId = InB, FirstName = "b" } };
            var svc = new TranslationService(Fake<IMapper>.Create(), Repo<Translation, ITranslationRepository>.Over(rows), Tenant(User(personId: Caller)));

            var all = (await svc.ToListAsync()).ToList();

            Assert.Equal(new[] { InA }, all.Select(r => r.PersonId));
        }

        [Fact]
        public async Task Control_an_unrestricted_caller_reads_every_translation()
        {
            var role = Guid.NewGuid();
            var rows = new List<Translation> { new() { PersonId = InA }, new() { PersonId = InB } };
            var svc = new TranslationService(Fake<IMapper>.Create(), Repo<Translation, ITranslationRepository>.Over(rows),
                Tenant(User(personId: Caller, roleIds: role), globalRoles: new[] { role }));

            Assert.Equal(2, (await svc.ToListAsync()).Count());
        }

        [Fact]
        public async Task Translation_single_reads_of_another_tenant_return_nothing()
        {
            var rows = new List<Translation> { new() { PersonId = InB } };
            var svc = new TranslationService(Fake<IMapper>.Create(), Repo<Translation, ITranslationRepository>.Over(rows), Tenant(User(personId: Caller)));
            Assert.Null(await svc.FindAsync(new Filter()));
        }

        [Fact]
        public async Task Document_reads_are_limited_through_the_parent_person()
        {
            var eduA = new Education { Id = Guid.NewGuid(), PersonId = InA };
            var eduB = new Education { Id = Guid.NewGuid(), PersonId = InB };
            var docs = new List<EducationDocument> { new() { Id = Guid.NewGuid(), EducationId = eduA.Id }, new() { Id = Guid.NewGuid(), EducationId = eduB.Id } };
            var svc = new EducationDocumentService(Fake<IMapper>.Create(), Repo<EducationDocument, IEducationDocumentRepository>.Over(docs),
                Tenant(User(personId: Caller)), Repo<Education, IEducationRepository>.Over(new List<Education> { eduA, eduB }));

            var visible = (await svc.ToListAsync()).ToList();

            Assert.Equal(new[] { eduA.Id }, visible.Select(d => d.EducationId));
        }

        [Fact]
        public async Task A_caller_without_person_id_reads_no_translation()
        {
            var rows = new List<Translation> { new() { PersonId = InA } };
            var svc = new TranslationService(Fake<IMapper>.Create(), Repo<Translation, ITranslationRepository>.Over(rows), Tenant(User()));
            Assert.Empty(await svc.ToListAsync());
        }

        // ── Count ───────────────────────────────────────────────────────────────

        [Fact]
        public async Task Count_is_the_tenant_count_unless_unrestricted()
        {
            var person = Fake<IPersonService>.Create(m => m.Name == "CountAsync" ? Task.FromResult(9999) : null);
            var controller = new PersonController(person);

            var tenantCount = (PersonCountDto)((OkObjectResult)(await controller.Count(Tenant(User(personId: Caller)))).Result!).Value!;
            Assert.Equal(2, tenantCount.Count); // the caller and the one other member of A

            var role = Guid.NewGuid();
            var total = (PersonCountDto)((OkObjectResult)(await controller.Count(
                Tenant(User(personId: Caller, roleIds: role), globalRoles: new[] { role }))).Result!).Value!;
            Assert.Equal(9999, total.Count);
        }

        // ── Harness ─────────────────────────────────────────────────────────────

        public class UnmarkedController : ControllerBase
        {
            [HttpGet] public IActionResult Leak() => Ok();
            [HttpGet][SignedInAllowed("test")] public IActionResult Marked() => Ok();
        }

        private static AuthorizationFilterContext Context(Type controller, string action, ClaimsPrincipal user)
        {
            var descriptor = new ControllerActionDescriptor
            {
                ControllerTypeInfo = controller.GetTypeInfo(),
                MethodInfo = controller.GetMethod(action)!,
                ActionName = action,
                ControllerName = controller.Name,
            };
            var http = new DefaultHttpContext { User = user };
            return new AuthorizationFilterContext(new ActionContext(http, new RouteData(), descriptor), new List<IFilterMetadata>());
        }

        private static ClaimsPrincipal User(Guid? personId = null, string? roles = null, Guid? roleIds = null)
        {
            var claims = new List<Claim>();
            if (personId is Guid p) claims.Add(new Claim("personId", p.ToString()));
            if (roles != null) claims.Add(new Claim(ClaimTypes.Role, roles));
            if (roleIds is Guid r) claims.Add(new Claim("roleId", r.ToString()));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
        }

        /// <summary>Company A holds the caller and InA; company B holds InB.</summary>
        private static TenantVisibility Tenant(ClaimsPrincipal user, Guid[]? globalRoles = null)
        {
            var members = new Dictionary<Guid, List<Guid>> { [CompanyA] = new() { Caller, InA }, [CompanyB] = new() { InB } };
            var companies = Fake<ICompanyPersonService>.Create(m => m.Name switch
            {
                "ListCompanyIdsByPersonAsync" => null, // answered by args below
                _ => null,
            }, (m, args) => m.Name switch
            {
                "ListCompanyIdsByPersonAsync" => Task.FromResult(members.Where(kv => kv.Value.Contains((Guid)args[0]!)).Select(kv => kv.Key).ToList()),
                "ListPersonIdsByCompanyAsync" => Task.FromResult(members.TryGetValue((Guid)args[0]!, out var l) ? l.ToList() : new List<Guid>()),
                "IsAssignedAsync" => Task.FromResult(members.TryGetValue((Guid)args[0]!, out var l2) && l2.Contains((Guid)args[1]!)),
                _ => null,
            });
            var grants = (globalRoles ?? Array.Empty<Guid>()).Select(r => new RoleAccess { GrantedToRoleId = r, PersonId = null }).ToList();
            var roleAccess = Repo<RoleAccess, IRoleAccessRepository>.Over(grants);
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } };
            return new TenantVisibility(companies, roleAccess, accessor);
        }

        /// <summary>An in-memory repository over a list: filters are compiled and applied.</summary>
        public class Repo<T, TI> : DispatchProxy where T : class
        {
            private List<T> _rows = new();

            public static TI Over(List<T> rows)
            {
                var proxy = Create<TI, Repo<T, TI>>();
                ((Repo<T, TI>)(object)proxy!)._rows = rows;
                return proxy;
            }

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                var filter = args?.FirstOrDefault() is Expression<Func<T, bool>> e ? e.Compile() : null;
                var matched = filter == null ? _rows : _rows.Where(filter).ToList();
                return method!.Name switch
                {
                    "ToListAsync" => Task.FromResult<IEnumerable<T>>(matched.ToList()),
                    "CountAsync" => Task.FromResult(matched.Count),
                    "FindAsync" => Task.FromResult(_rows.FirstOrDefault()),
                    "SingleAsync" => Task.FromResult(_rows.FirstOrDefault()),
                    _ => Fake<object>.Default(method.ReturnType),
                };
            }
        }

        /// <summary>Any interface: answers from <c>byArgs</c>, else <c>make</c>, else a default.</summary>
        public class Fake<TI> : DispatchProxy
        {
            private Func<MethodInfo, object?> _make = _ => null;
            private Func<MethodInfo, object?[], object?> _byArgs = (_, _) => null;

            public static TI Create(Func<MethodInfo, object?>? make = null, Func<MethodInfo, object?[], object?>? byArgs = null)
            {
                var proxy = Create<TI, Fake<TI>>();
                var self = (Fake<TI>)(object)proxy!;
                if (make != null) self._make = make;
                if (byArgs != null) self._byArgs = byArgs;
                return proxy;
            }

            protected override object? Invoke(MethodInfo? method, object?[]? args)
                => _byArgs(method!, args ?? Array.Empty<object?>()) ?? _make(method!) ?? Default(method!.ReturnType);

            public static object? Default(Type type)
            {
                if (type == typeof(void)) return null;
                if (type == typeof(Task)) return Task.CompletedTask;
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                {
                    var inner = type.GetGenericArguments()[0];
                    return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner)
                        .Invoke(null, new[] { inner.IsValueType ? Activator.CreateInstance(inner) : null });
                }
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            }
        }
    }
}
