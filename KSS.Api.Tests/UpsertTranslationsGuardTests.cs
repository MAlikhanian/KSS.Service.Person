using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using KSS.Api.Controller;
using KSS.Api.ServiceExtention;
using KSS.Dto;
using KSS.Helper.CustomAttribute;
using KSS.Service.IService;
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
    /// PUT /Api/Person/UpsertTranslations writes a person's names only for a caller holding
    /// Person.Information.Modify AND Edit (level 2) on that person's Information section.
    /// Real MVC pipeline in-process (routing, authentication, authorization, the controller's
    /// own filters); the person service is a recording fake, so a refused call provably wrote
    /// nothing. No server, no port, no database.
    /// </summary>
    public class UpsertTranslationsGuardTests
    {
        private const string Modify = "Person.Information.Modify";
        private const string PermissionsHeader = "X-Test-Permissions";
        private static readonly Guid CallerId = Guid.Parse("00000000-0000-0000-0000-0000000000f1");
        private static readonly Guid TargetId = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

        [Fact]
        public void Action_requires_exactly_Information_Modify()
        {
            var method = typeof(PersonController).GetMethod(nameof(PersonController.UpsertTranslations))!;
            var gate = Assert.Single(method.GetCustomAttributes<HasPermissionAttribute>(inherit: true));
            Assert.Equal(HasPermissionAttribute.PolicyPrefix + Modify, gate.Policy);
        }

        [Theory]
        [InlineData("")]                          // a self-registered user: no permissions
        [InlineData("Person.Information.Read")]   // read only
        public async Task Without_the_permission_403_and_nothing_written(string permissions)
        {
            var person = RecordingPersonService.Create();
            var status = await Send(person, permissions, informationLevel: 2);
            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.DoesNotContain(nameof(IPersonService.UpsertTranslationsAsync), person.Calls);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public async Task With_the_permission_but_below_Edit_on_that_person_403_and_nothing_written(int level)
        {
            var person = RecordingPersonService.Create();
            var status = await Send(person, Modify, informationLevel: level);
            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.DoesNotContain(nameof(IPersonService.UpsertTranslationsAsync), person.Calls);
        }

        [Fact]
        public async Task Holder_with_Edit_on_that_person_writes()
        {
            var person = RecordingPersonService.Create();
            var status = await Send(person, Modify, informationLevel: 2);
            Assert.Equal(StatusCodes.Status204NoContent, status);
            Assert.Contains(nameof(IPersonService.UpsertTranslationsAsync), person.Calls);
        }

        [Fact]
        public async Task The_level_is_asked_for_the_target_person_and_the_caller()
        {
            var person = RecordingPersonService.Create();
            var access = FixedAccess.Create(2);
            await Send(person, Modify, access);
            var asked = Assert.Single(((FixedAccess)(object)access).Asked);
            Assert.Equal((TargetId, CallerId), asked);
        }

        // ── In-process pipeline ─────────────────────────────────────────────────

        private static Task<int> Send(RecordingPersonService person, string permissions, int informationLevel)
            => Send(person, permissions, FixedAccess.Create(informationLevel));

        private static async Task<int> Send(RecordingPersonService person, string permissions, IAccessService access)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            var diagnostics = new DiagnosticListener("KSS.Api.Tests");
            services.AddSingleton(diagnostics);
            services.AddSingleton<DiagnosticSource>(diagnostics);
            services.AddSingleton<IWebHostEnvironment>(new TestEnvironment());
            services.AddSingleton<IHostEnvironment>(sp => sp.GetRequiredService<IWebHostEnvironment>());
            services.AddRouting();
            services.AddAuthentication(TestAuthHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
            services.AddAuthorization();
            services.AddBaseServiceExtention(new ConfigurationBuilder().Build());
            services.AddControllers().AddApplicationPart(typeof(PersonController).Assembly);

            services.AddSingleton<IPersonService>((IPersonService)(object)person);
            services.AddSingleton(access);
            // The caller is an active member of an active company, so RequireActiveCompanyFilter passes.
            services.AddSingleton<ICurrentCompany>(new FixedCompany());
            services.AddSingleton<ICompanyPersonService>(MemberEverywhere.Create());

            await using var sp = services.BuildServiceProvider();
            var app = new ApplicationBuilder(sp);
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(e => e.MapControllers());
            var pipeline = app.Build();

            await using var scope = sp.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Method = HttpMethods.Put;
            context.Request.Path = "/Api/Person/UpsertTranslations";
            context.Request.Headers[PermissionsHeader] = permissions;
            var bytes = Encoding.UTF8.GetBytes(
                $"{{\"personId\":\"{TargetId}\",\"translations\":[{{\"languageId\":12,\"firstName\":\"a\",\"lastName\":\"b\"}}]}}");
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
            context.Response.Body = new MemoryStream();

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
                if (!Request.Headers.TryGetValue(PermissionsHeader, out var raw))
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
            public string ApplicationName { get; set; } = typeof(PersonController).Assembly.GetName().Name!;
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
            public string EnvironmentName { get; set; } = Environments.Production;
        }

        private sealed class FixedCompany : ICurrentCompany
        {
            public Guid? CompanyId { get; } = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
        }

        /// <summary>Records every call by name; returns completed tasks and defaults.</summary>
        public class RecordingPersonService : DispatchProxy
        {
            public List<string> Calls { get; } = new();

            public static RecordingPersonService Create() => (RecordingPersonService)(object)Create<IPersonService, RecordingPersonService>();

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                Calls.Add(method!.Name);
                return Default(method.ReturnType);
            }
        }

        /// <summary>Answers GetLevelsAsync with a fixed Information level and records who was asked about.</summary>
        public class FixedAccess : DispatchProxy
        {
            private int _information;
            public List<(Guid PersonId, Guid CallerId)> Asked { get; } = new();

            public static IAccessService Create(int information)
            {
                var proxy = Create<IAccessService, FixedAccess>();
                ((FixedAccess)(object)proxy)._information = information;
                return proxy;
            }

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                if (method!.Name == nameof(IAccessService.GetLevelsAsync))
                {
                    Asked.Add(((Guid)args![0]!, (Guid)args[1]!));
                    return Task.FromResult(new AccessLevelsDto { Information = _information });
                }
                return Default(method.ReturnType);
            }
        }

        /// <summary>IsAssignedAsync is true for every pair; everything else is a default.</summary>
        public class MemberEverywhere : DispatchProxy
        {
            public static ICompanyPersonService Create() => Create<ICompanyPersonService, MemberEverywhere>();

            protected override object? Invoke(MethodInfo? method, object?[]? args) =>
                method!.Name == nameof(ICompanyPersonService.IsAssignedAsync) ? Task.FromResult(true) : Default(method.ReturnType);
        }

        private static object? Default(Type type)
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
