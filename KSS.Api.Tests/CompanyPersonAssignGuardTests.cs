using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using AutoMapper;
using KSS.Api.Controller;
using KSS.Api.ServiceExtention;
using KSS.Entity;
using KSS.Helper.CustomAttribute;
using KSS.Repository.IRepository;
using KSS.Service.IService;
using KSS.Service.Service;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// Assign and Unassign on CompanyPersonController are gated by Person.Information.Modify.
    /// The requests run through the real MVC pipeline in-process (routing, authentication,
    /// authorization, the controller's own filters, the real CompanyPersonService), with no
    /// server, no port and no database: the repository is a recording fake, so the tests
    /// can assert that a refused caller never reaches it.
    /// </summary>
    public class CompanyPersonAssignGuardTests
    {
        private const string InformationModify = "Person.Information.Modify";
        private const string CallerHeader = "X-Test-Permissions";
        private static readonly Guid CompanyId = Guid.Parse("00000000-0000-0000-0000-e0e0000000c1");
        private static readonly Guid PersonId = Guid.Parse("00000000-0000-0000-0000-e0e0000000a1");
        private static readonly Guid CallerId = Guid.Parse("00000000-0000-0000-0000-e0e0000000f1");

        // ── The attribute is present and exact ──────────────────────────────────

        [Theory]
        [InlineData("Assign")]
        [InlineData("Unassign")]
        public void Action_requires_exactly_Information_Modify(string action)
        {
            var method = typeof(CompanyPersonController).GetMethod(action, BindingFlags.Public | BindingFlags.Instance)!;
            var gate = Assert.Single(method.GetCustomAttributes<HasPermissionAttribute>(inherit: true));
            Assert.Equal(HasPermissionAttribute.PolicyPrefix + InformationModify, gate.Policy);
        }

        // ── Refused callers: 403 and the repository is never touched ─────────────

        public static IEnumerable<object?[]> RefusedCallers => new[]
        {
            new object?[] { "" },                                   // self-registered, 0 permissions
            new object?[] { "Person.Information.Read" },            // read-only
            new object?[] { "person.information.modify" },          // wrong case is not the claim
            new object?[] { "Person.CompanyPerson.Modify" },        // a name that is not the gate
        };

        [Theory]
        [MemberData(nameof(RefusedCallers))]
        public async Task Assign_refused_with_403_and_no_row_written(string permissions)
        {
            var repo = RecordingRepository.Create(existingRow: false);
            var status = await Send(repo, "Api/CompanyPerson/Assign", AssignBody, permissions);

            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.Empty(repo.Calls);
        }

        [Theory]
        [MemberData(nameof(RefusedCallers))]
        public async Task Unassign_refused_with_403_and_no_row_removed(string permissions)
        {
            var repo = RecordingRepository.Create(existingRow: true);
            var status = await Send(repo, $"Api/CompanyPerson/Unassign/{CompanyId}/{PersonId}", null, permissions);

            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.Empty(repo.Calls);
        }

        // ── Holders pass, and the write really reaches the repository ────────────

        [Theory]
        [InlineData(InformationModify)]
        [InlineData("Person.Information.Read," + InformationModify)]
        public async Task Assign_allowed_for_holder_and_row_written(string permissions)
        {
            var repo = RecordingRepository.Create(existingRow: false);
            var status = await Send(repo, "Api/CompanyPerson/Assign", AssignBody, permissions);

            Assert.Equal(StatusCodes.Status200OK, status);
            Assert.Contains("AddAsync", repo.Calls);
        }

        [Theory]
        [InlineData(InformationModify)]
        [InlineData("Person.Information.Read," + InformationModify)]
        public async Task Unassign_allowed_for_holder_and_row_removed(string permissions)
        {
            var repo = RecordingRepository.Create(existingRow: true);
            var status = await Send(repo, $"Api/CompanyPerson/Unassign/{CompanyId}/{PersonId}", null, permissions);

            Assert.Equal(StatusCodes.Status204NoContent, status);
            Assert.Contains("Remove", repo.Calls);
        }

        // ── The target-company check: a holder who is not a member of the company is refused ──

        [Fact]
        public async Task Assign_holder_outside_the_target_company_403_and_no_row_written()
        {
            var repo = RecordingRepository.Create(existingRow: false);
            var status = await Send(repo, "Api/CompanyPerson/Assign", AssignBody, InformationModify, managesTarget: false);
            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.Empty(repo.Calls);
        }

        [Fact]
        public async Task Unassign_holder_outside_the_target_company_403_and_no_row_removed()
        {
            var repo = RecordingRepository.Create(existingRow: true);
            var status = await Send(repo, $"Api/CompanyPerson/Unassign/{CompanyId}/{PersonId}", null, InformationModify, managesTarget: false);
            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.Empty(repo.Calls);
        }

        [Fact]
        public async Task Unassign_self_from_a_company_needs_no_management_right()
        {
            var repo = RecordingRepository.Create(existingRow: true);
            var status = await Send(repo, $"Api/CompanyPerson/Unassign/{CompanyId}/{CallerId}", null, InformationModify, managesTarget: false);
            Assert.Equal(StatusCodes.Status204NoContent, status);
            Assert.Contains("Remove", repo.Calls);
        }

        private sealed class FixedGuard : ICompanyManagementGuard
        {
            private readonly bool _allowed;
            public FixedGuard(bool allowed) => _allowed = allowed;
            public Task<bool> CanManageAsync(Guid companyId) => Task.FromResult(_allowed);
        }

        // ── Control: an unauthenticated request is challenged, not forbidden ─────

        [Fact]
        public async Task Unauthenticated_request_is_challenged_and_never_reaches_the_repository()
        {
            var repo = RecordingRepository.Create(existingRow: false);
            var status = await Send(repo, "Api/CompanyPerson/Assign", AssignBody, permissions: null);

            Assert.Equal(StatusCodes.Status401Unauthorized, status);
            Assert.Empty(repo.Calls);
        }

        // ── In-process pipeline ─────────────────────────────────────────────────

        private static string AssignBody => $"{{\"companyId\":\"{CompanyId}\",\"personId\":\"{PersonId}\"}}";

        /// <param name="permissions">null = no credentials; "" = authenticated with no permission claim.</param>
        private static Task<int> Send(RecordingRepository repo, string path, string? body, string? permissions)
            => Send(repo, path, body, permissions, managesTarget: true);

        /// <param name="managesTarget">Whether the caller passes the target-company check (member of it, or SuperAdmin).</param>
        private static async Task<int> Send(RecordingRepository repo, string path, string? body, string? permissions, bool managesTarget)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            // Normally supplied by the host; MVC's request delegate factory needs them.
            var diagnostics = new DiagnosticListener("KSS.Api.Tests");
            services.AddSingleton(diagnostics);
            services.AddSingleton<DiagnosticSource>(diagnostics);
            services.AddSingleton<IWebHostEnvironment>(new TestEnvironment());
            services.AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>());
            services.AddRouting();
            services.AddAuthentication(TestAuthHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
            services.AddAuthorization();
            // The application's own registration of the permission provider, handler and filter.
            services.AddBaseServiceExtention(new ConfigurationBuilder().Build());
            services.AddControllers().AddApplicationPart(typeof(CompanyPersonController).Assembly);

            services.AddSingleton<ICompanyPersonRepository>((ICompanyPersonRepository)(object)repo);
            services.AddSingleton<IMapper>(NullMapper.Create());
            services.AddScoped<ICompanyPersonService, CompanyPersonService>();
            services.AddSingleton<ICompanyManagementGuard>(new FixedGuard(managesTarget));

            await using var sp = services.BuildServiceProvider();
            var app = new ApplicationBuilder(sp);
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(e => e.MapControllers());
            var pipeline = app.Build();

            await using var scope = sp.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Method = HttpMethods.Post;
            context.Request.Path = "/" + path;
            context.Response.Body = new MemoryStream();
            if (permissions != null) context.Request.Headers[CallerHeader] = permissions;
            if (body != null)
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = bytes.Length;
                context.Request.Body = new MemoryStream(bytes);
            }

            await pipeline(context);
            return context.Response.StatusCode;
        }

        private sealed class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
        {
            public const string Scheme = "Test";

            public TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
                : base(options, logger, encoder) { }

            protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            {
                if (!Request.Headers.TryGetValue(CallerHeader, out var raw))
                    return Task.FromResult(AuthenticateResult.NoResult());

                var claims = new List<Claim> { new("personId", CallerId.ToString()) };
                claims.AddRange(raw.ToString()
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(p => new Claim("permission", p)));
                var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme));
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme)));
            }
        }

        private sealed class TestEnvironment : IWebHostEnvironment
        {
            public string WebRootPath { get; set; } = AppContext.BaseDirectory;
            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
            public string ApplicationName { get; set; } = typeof(CompanyPersonController).Assembly.GetName().Name!;
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
            public string EnvironmentName { get; set; } = Environments.Production;
        }

        /// <summary>Records every repository call by method name; never touches a database.</summary>
        public class RecordingRepository : DispatchProxy
        {
            public List<string> Calls { get; } = new();
            private bool _existingRow;

            public static RecordingRepository Create(bool existingRow)
            {
                var proxy = Create<ICompanyPersonRepository, RecordingRepository>();
                var repo = (RecordingRepository)(object)proxy;
                repo._existingRow = existingRow;
                return repo;
            }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                Calls.Add(targetMethod!.Name);
                object? value = targetMethod.Name.StartsWith("SingleOrDefault") && _existingRow
                    ? new CompanyPerson { CompanyId = CompanyId, PersonId = PersonId }
                    : null;
                return Returning(targetMethod.ReturnType, value);
            }
        }

        /// <summary>
        /// An IMapper that returns an empty destination object (so Ok(dto) is a real 200, not the
        /// 204 MVC writes for a null body); the tests assert status and repository calls only.
        /// </summary>
        public class NullMapper : DispatchProxy
        {
            public static IMapper Create() => Create<IMapper, NullMapper>();

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            {
                var type = targetMethod!.ReturnType;
                var empty = type.IsClass && type != typeof(string) && type.GetConstructor(Type.EmptyTypes) != null
                    ? Activator.CreateInstance(type)
                    : null;
                return Returning(type, empty);
            }
        }

        private static object? Returning(Type type, object? value)
        {
            if (type == typeof(void)) return null;
            if (type == typeof(Task)) return Task.CompletedTask;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = type.GetGenericArguments()[0];
                var result = value != null && inner.IsInstanceOfType(value) ? value : Default(inner);
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, new[] { result });
            }
            return value != null && type.IsInstanceOfType(value) ? value : Default(type);
        }

        private static object? Default(Type type) => type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}
