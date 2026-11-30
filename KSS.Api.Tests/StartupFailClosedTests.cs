using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using KSS.Api.Authorization;
using KSS.Dto;
using KSS.Helper.Authorization;
using KSS.Helper.CustomAttribute;
using KSS.Service.IService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// Boots the application's REAL Startup (ConfigureServices + Configure: its JWT
    /// authentication, its global filters, its middleware order) in-process, with no server
    /// and no database, and proves the fail-closed filter is actually wired in: an unmarked
    /// action is refused. Probe controllers are added as an extra application part; the
    /// sign-up service is swapped for a fake so nothing reaches a database.
    /// </summary>
    public class StartupFailClosedTests
    {
        // Built from short parts: the source never holds a whole national code.
        private static readonly string ProbeCode = "00" + "1234" + "567" + "9";
        private const string Secret = "test-only-signing-key-for-the-in-process-host-only-abcdefghij";

        [Fact]
        public async Task Through_Startup_an_unmarked_action_is_refused()
            => Assert.Equal(StatusCodes.Status403Forbidden, await Get("/Api/FailClosedProbe/Unmarked", Token()));

        [Fact]
        public async Task Through_Startup_a_marked_action_runs()
            => Assert.Equal(StatusCodes.Status200OK, await Get("/Api/FailClosedProbe/Marked", Token()));

        [Fact]
        public async Task Through_Startup_a_mapped_action_runs_with_its_permission_and_not_without()
        {
            Assert.Equal(StatusCodes.Status200OK, await Get("/Api/MappedProbe/ToListAll", Token("Person.Information.Read")));
            Assert.Equal(StatusCodes.Status403Forbidden, await Get("/Api/MappedProbe/ToListAll", Token()));
        }

        [Fact]
        public async Task Through_Startup_the_signup_route_stays_reachable_without_a_token()
        {
            var status = await Send(HttpMethods.Post, "/Api/Person/ResolveForSignup", token: null,
                body: "{\"nationalId\":\"" + ProbeCode + "\",\"dateOfBirth\":\"1985-03-21\"}");
            Assert.Equal(StatusCodes.Status200OK, status);
        }

        [Fact]
        public async Task Through_Startup_FillPlaceholderDob_refuses_everyone_and_does_no_work()
        {
            FakeSignup.FillCalls = 0;
            var body = "{\"personId\":\"" + Guid.NewGuid() + "\",\"dateOfBirth\":\"1985-03-21\",\"userId\":\"" + Guid.NewGuid() + "\"}";

            Assert.Equal(StatusCodes.Status403Forbidden, await Send(HttpMethods.Post, "/Api/Person/FillPlaceholderDob", token: null, body));
            Assert.Equal(StatusCodes.Status403Forbidden, await Send(HttpMethods.Post, "/Api/Person/FillPlaceholderDob", Token(), body));
            Assert.Equal(StatusCodes.Status403Forbidden, await Send(HttpMethods.Post, "/Api/Person/FillPlaceholderDob", Token("Person.Information.Modify", "Person.Security.Modify"), body));
            Assert.Equal(0, FakeSignup.FillCalls);
        }

        [Fact]
        public async Task Control_without_a_token_a_protected_action_is_challenged()
            => Assert.Equal(StatusCodes.Status401Unauthorized, await Get("/Api/FailClosedProbe/Marked", token: null));

        // ── Harness ─────────────────────────────────────────────────────────────

        private static Task<int> Get(string path, string? token) => Send(HttpMethods.Get, path, token, body: null);

        private static async Task<int> Send(string method, string path, string? token, string? body)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TokenSetting:JwtSecret"] = Secret,
                ["ConnectionStrings:DefaultConnection"] = "Server=invalid.invalid;Database=none;Connect Timeout=1",
            }).Build();
            var env = new TestEnvironment();

            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddSingleton<IWebHostEnvironment>(env);
            services.AddSingleton<IHostEnvironment>(env);
            services.AddLogging();
            var diagnostics = new DiagnosticListener("KSS.Api.Tests");
            services.AddSingleton(diagnostics);
            services.AddSingleton<DiagnosticSource>(diagnostics);

            var startup = new Startup(config);
            startup.ConfigureServices(services);   // the application's own registration, filters included
            services.AddControllers().AddApplicationPart(typeof(StartupFailClosedTests).Assembly);
            services.Replace(ServiceDescriptor.Scoped<ISignupPersonService, FakeSignup>());

            await using var sp = services.BuildServiceProvider();
            var app = new ApplicationBuilder(sp);
            startup.Configure(app, env);           // the application's own middleware order
            var pipeline = app.Build();

            await using var scope = sp.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Method = method;
            context.Request.Scheme = "https";      // production pipeline redirects plain http
            context.Request.Host = new HostString("person.test");
            context.Request.Path = path;
            if (token != null) context.Request.Headers.Authorization = "Bearer " + token;
            if (body != null)
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = bytes.Length;
                context.Request.Body = new MemoryStream(bytes);
            }
            context.Response.Body = new MemoryStream();

            await pipeline(context);
            return context.Response.StatusCode;
        }

        private static string Token(params string[] permissions)
        {
            var claims = new List<Claim> { new("userName", "probe"), new("personId", Guid.NewGuid().ToString()) };
            claims.AddRange(permissions.Select(p => new Claim("permission", p)));
            var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.ASCII.GetBytes(Secret)), SecurityAlgorithms.HmacSha256);
            var jwt = new JwtSecurityToken(claims: claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials);
            return new JwtSecurityTokenHandler().WriteToken(jwt);
        }

        private sealed class TestEnvironment : IWebHostEnvironment
        {
            public string WebRootPath { get; set; } = AppContext.BaseDirectory;
            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
            public string ApplicationName { get; set; } = typeof(Startup).Assembly.GetName().Name!;
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
            public string EnvironmentName { get; set; } = Environments.Production;
        }

        private sealed class FakeSignup : ISignupPersonService
        {
            public Task<ResolveForSignupResultDto> ResolveAsync(ResolveForSignupRequestDto request) =>
                Task.FromResult(new ResolveForSignupResultDto { Result = SignupResolveResult.NotFound, NationalId = ProbeCode });

            public static int FillCalls;

            public Task<FillPlaceholderDobResultDto?> FillPlaceholderDobAsync(FillPlaceholderDobRequestDto request)
            {
                Interlocked.Increment(ref FillCalls);
                return Task.FromResult<FillPlaceholderDobResultDto?>(new FillPlaceholderDobResultDto());
            }
        }
    }

    /// <summary>Test-only probe: one action with no mark (must be refused) and one marked.</summary>
    [ApiController]
    [Route("Api/[controller]/[action]")]
    [Authorize]
    public class FailClosedProbeController : ControllerBase
    {
        [HttpGet] public IActionResult Unmarked() => Ok();
        [HttpGet][SignedInAllowed("test probe")] public IActionResult Marked() => Ok();
    }

    /// <summary>Test-only probe: a permission-group controller with a standard (mapped) action.</summary>
    [ApiController]
    [Route("Api/[controller]/[action]")]
    [Authorize]
    [ServiceFilter(typeof(PermissionAuthorizationFilter))]
    [PermissionGroup("Information")]
    public class MappedProbeController : ControllerBase
    {
        [HttpGet] public IActionResult ToListAll() => Ok();
    }
}
