using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using KSS.Api.Authorization;
using KSS.Dto;
using KSS.Service.IService;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace KSS.Api.Tests
{
    /// <summary>
    /// Service-to-service tokens through the REAL Startup, in-process, with real signed tokens.
    /// Every key is generated at run time: the P-256 pairs for the service scheme and the
    /// symmetric key for user tokens. No key material is in the source. The person services are
    /// fakes, so nothing reaches a database.
    /// </summary>
    public class StartupServiceAuthTests
    {
        private const string Issuer = "auth-service";
        private const string Audience = "person-signup";
        private const string Resolve = "/Api/Person/ResolveForSignup";
        private const string Fill = "/Api/Person/FillPlaceholderDob";
        private const string Create = "/Api/Person/AddWithTranslation";
        private const string Me = "/Api/Person/Me";

        private static readonly string UserKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        private static readonly ECDsa KeyOne = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private static readonly ECDsa KeyTwo = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private static readonly ECDsa Stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private static readonly string ResolveBody = "{\"nationalId\":\"" + ("00" + "1234" + "567" + "9") + "\"}";

        // ── Switch OFF: today's behaviour exactly ───────────────────────────────

        [Fact]
        public async Task Off_the_signup_route_is_reachable_without_a_token()
        {
            var (status, calls) = await Post(Resolve, token: null, Config(enabled: false));
            Assert.Equal(StatusCodes.Status200OK, status);
            Assert.Equal(1, calls.Resolve);
        }

        [Fact]
        public async Task Off_a_user_token_still_works_on_a_user_route()
            => Assert.Equal(StatusCodes.Status200OK, (await Get(Me, UserToken(), Config(enabled: false))).Status);

        // ── Switch ON: the refusal matrix ───────────────────────────────────────

        [Fact]
        public async Task On_a_valid_service_token_is_accepted()
        {
            var (status, calls) = await Post(Resolve, ServiceToken(), Config(enabled: true));
            Assert.Equal(StatusCodes.Status200OK, status);
            Assert.Equal(1, calls.Resolve);
        }

        [Fact]
        public async Task On_the_create_route_accepts_a_valid_service_token()
        {
            var (status, calls) = await Post(Create, ServiceToken(), Config(enabled: true), CreateBody());
            Assert.True(status is StatusCodes.Status200OK or StatusCodes.Status204NoContent, $"status {status}");
            Assert.Equal(1, calls.Create);
        }

        public static IEnumerable<object?[]> RefusedWith401() => new[]
        {
            new object?[] { "no token", null },
            new object?[] { "wrong audience", ServiceToken(audience: "someone-else") },
            new object?[] { "wrong issuer", ServiceToken(issuer: "not-auth") },
            new object?[] { "expired", ServiceToken(issuedAgo: TimeSpan.FromMinutes(10), lifetime: TimeSpan.FromMinutes(5)) },
            new object?[] { "lives longer than 300 s", ServiceToken(lifetime: TimeSpan.FromMinutes(10)) },
            new object?[] { "unknown kid", ServiceToken(key: Stranger, kid: "unknown-kid") },
            new object?[] { "no kid", ServiceToken(kid: null) },
            new object?[] { "right kid, wrong key", ServiceToken(key: Stranger, kid: "test-one") },
            new object?[] { "a user HS256 token", UserToken() },
        };

        [Theory]
        [MemberData(nameof(RefusedWith401))]
        public async Task On_the_service_route_refuses_with_401_and_does_no_work(string why, string? token)
        {
            var (status, calls) = await Post(Resolve, token, Config(enabled: true));
            Assert.True(status == StatusCodes.Status401Unauthorized, $"{why}: status {status}");
            Assert.Equal(0, calls.Resolve);
        }

        [Fact]
        public async Task On_a_valid_token_for_another_caller_is_403()
        {
            var (status, calls) = await Post(Resolve, ServiceToken(svc: "company"), Config(enabled: true));
            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.Equal(0, calls.Resolve);
        }

        [Fact]
        public async Task On_a_service_token_is_refused_on_a_user_route()
            => Assert.Equal(StatusCodes.Status401Unauthorized, (await Get(Me, ServiceToken(), Config(enabled: true))).Status);

        [Fact]
        public async Task On_a_user_token_still_works_on_a_user_route_with_HS256_pinned()
            => Assert.Equal(StatusCodes.Status200OK, (await Get(Me, UserToken(), Config(enabled: true))).Status);

        [Fact]
        public async Task On_FillPlaceholderDob_refuses_even_a_valid_service_token()
        {
            var (status, calls) = await Post(Fill, ServiceToken(), Config(enabled: true), FillBody());
            Assert.Equal(StatusCodes.Status403Forbidden, status);
            Assert.Equal(0, calls.Fill);
        }

        // ── Signature format: JWT ES256 is raw r||s (IEEE P1363), 64 bytes, not DER ──

        [Fact]
        public void The_test_tokens_carry_a_raw_64_byte_r_s_signature_and_the_scheme_accepts_it()
        {
            var token = ServiceToken();
            var signature = Base64UrlEncoder.DecodeBytes(token.Split('.')[2]);
            Assert.Equal(64, signature.Length);   // P-256: 32-byte r || 32-byte s; a DER signature would be 70-72 bytes with a 0x30 header

            var options = ServiceAuthOptions.FromConfiguration(Config(enabled: true));
            var result = new JsonWebTokenHandler().ValidateTokenAsync(token, options.ValidationParameters()).GetAwaiter().GetResult();
            Assert.True(result.IsValid, result.Exception?.GetType().Name);
        }

        [Fact]
        public void Control_a_DER_encoded_signature_of_the_same_token_is_refused()
        {
            var parts = ServiceToken().Split('.');
            var raw = Base64UrlEncoder.DecodeBytes(parts[2]);
            var der = KeyOne.SignData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            Assert.NotEqual(raw.Length, der.Length);
            var tampered = parts[0] + "." + parts[1] + "." + Base64UrlEncoder.Encode(der);

            var options = ServiceAuthOptions.FromConfiguration(Config(enabled: true));
            var result = new JsonWebTokenHandler().ValidateTokenAsync(tampered, options.ValidationParameters()).GetAwaiter().GetResult();
            Assert.False(result.IsValid);
        }

        // ── Rotation: two kids accepted; a removed kid is refused ────────────────

        [Fact]
        public async Task Rotation_accepts_both_kids_and_refuses_a_removed_one()
        {
            var both = Config(enabled: true, includeSecondKey: true);
            Assert.Equal(StatusCodes.Status200OK, (await Post(Resolve, ServiceToken(key: KeyOne, kid: "test-one"), both)).Status);
            Assert.Equal(StatusCodes.Status200OK, (await Post(Resolve, ServiceToken(key: KeyTwo, kid: "test-two"), both)).Status);

            var onlyTwo = Config(enabled: true, includeFirstKey: false, includeSecondKey: true);
            Assert.Equal(StatusCodes.Status401Unauthorized, (await Post(Resolve, ServiceToken(key: KeyOne, kid: "test-one"), onlyTwo)).Status);
        }

        // ── Misconfiguration fails at startup ───────────────────────────────────

        [Fact]
        public void On_with_no_public_key_fails_at_startup()
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                ServiceAuthOptions.FromConfiguration(Config(enabled: true, includeFirstKey: false)));
            Assert.Contains("no public keys", ex.Message);
        }

        [Fact]
        public void Off_with_no_public_key_starts()
            => Assert.False(ServiceAuthOptions.FromConfiguration(Config(enabled: false, includeFirstKey: false)).Enabled);

        // ── Tokens ──────────────────────────────────────────────────────────────

        private static string ServiceToken(
            ECDsa? key = null, string? kid = "test-one", string issuer = Issuer, string audience = Audience,
            string svc = "auth", TimeSpan? issuedAgo = null, TimeSpan? lifetime = null)
        {
            var issuedAt = DateTime.UtcNow - (issuedAgo ?? TimeSpan.Zero);
            var signingKey = new ECDsaSecurityKey(key ?? KeyOne);
            if (kid != null) signingKey.KeyId = kid;
            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                IssuedAt = issuedAt,
                NotBefore = issuedAt,
                Expires = issuedAt + (lifetime ?? TimeSpan.FromMinutes(5)),
                Claims = new Dictionary<string, object> { ["svc"] = svc, ["sub"] = Issuer },
                SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.EcdsaSha256),
            });
        }

        private static string UserToken() =>
            new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Claims = new Dictionary<string, object> { ["userName"] = "probe", ["personId"] = Guid.NewGuid().ToString() },
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.ASCII.GetBytes(UserKey)), SecurityAlgorithms.HmacSha256),
            });

        private static IConfiguration Config(bool enabled, bool includeFirstKey = true, bool includeSecondKey = false)
        {
            var values = new Dictionary<string, string?>
            {
                ["TokenSetting:JwtSecret"] = UserKey,
                ["ConnectionStrings:DefaultConnection"] = "Server=invalid.invalid;Database=none;Connect Timeout=1",
                ["ServiceAuth:Enabled"] = enabled ? "true" : "false",
                ["ServiceAuth:Issuer"] = Issuer,
                ["ServiceAuth:Audience"] = Audience,
            };
            if (includeFirstKey) values["ServiceAuth:PublicKeys:test-one"] = KeyOne.ExportSubjectPublicKeyInfoPem();
            if (includeSecondKey) values["ServiceAuth:PublicKeys:test-two"] = KeyTwo.ExportSubjectPublicKeyInfoPem();
            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }

        private static string CreateBody() =>
            "{\"nationalId\":\"" + ("00" + "1234" + "567" + "9") + "\",\"translations\":[{\"languageId\":12,\"firstName\":\"a\",\"lastName\":\"b\"}]}";

        private static string FillBody() =>
            "{\"personId\":\"" + Guid.NewGuid() + "\",\"userId\":\"" + Guid.NewGuid() + "\"}";

        // ── The real host ───────────────────────────────────────────────────────

        public sealed class Calls
        {
            public int Resolve;
            public int Fill;
            public int Create;
        }

        private static Task<(int Status, Calls Calls)> Get(string path, string? token, IConfiguration config)
            => Send(HttpMethods.Get, path, token, config, body: null);

        private static Task<(int Status, Calls Calls)> Post(string path, string? token, IConfiguration config, string? body = null)
            => Send(HttpMethods.Post, path, token, config, body ?? ResolveBody);

        private static async Task<(int Status, Calls Calls)> Send(string method, string path, string? token, IConfiguration config, string? body)
        {
            var calls = new Calls();
            var env = new TestEnvironment();
            var services = new ServiceCollection();
            services.AddSingleton(config);
            services.AddSingleton<IWebHostEnvironment>(env);
            services.AddSingleton<IHostEnvironment>(env);
            services.AddLogging();
            var diagnostics = new DiagnosticListener("KSS.Api.Tests");
            services.AddSingleton(diagnostics);
            services.AddSingleton<DiagnosticSource>(diagnostics);

            var startup = new Startup(config);
            startup.ConfigureServices(services);
            services.Replace(ServiceDescriptor.Scoped<ISignupPersonService>(_ => new FakeSignup(calls)));
            services.Replace(ServiceDescriptor.Scoped<IPersonService>(_ => FakePerson.Create(calls)));

            await using var sp = services.BuildServiceProvider();
            var app = new ApplicationBuilder(sp);
            startup.Configure(app, env);
            var pipeline = app.Build();

            await using var scope = sp.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Method = method;
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("person.test");
            context.Request.Path = path;
            if (token != null) context.Request.Headers.Authorization = "Bearer " + token;
            if (body != null && method == HttpMethods.Post)
            {
                var bytes = Encoding.UTF8.GetBytes(body);
                context.Request.ContentType = "application/json";
                context.Request.ContentLength = bytes.Length;
                context.Request.Body = new MemoryStream(bytes);
            }
            context.Response.Body = new MemoryStream();

            await pipeline(context);
            return (context.Response.StatusCode, calls);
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
            private readonly Calls _calls;
            public FakeSignup(Calls calls) => _calls = calls;

            public Task<ResolveForSignupResultDto> ResolveAsync(ResolveForSignupRequestDto request)
            {
                Interlocked.Increment(ref _calls.Resolve);
                return Task.FromResult(new ResolveForSignupResultDto { Result = SignupResolveResult.NotFound });
            }

            public Task<FillPlaceholderDobResultDto?> FillPlaceholderDobAsync(FillPlaceholderDobRequestDto request)
            {
                Interlocked.Increment(ref _calls.Fill);
                return Task.FromResult<FillPlaceholderDobResultDto?>(new FillPlaceholderDobResultDto());
            }
        }

        /// <summary>IPersonService: GetSelfAsync and CreatePersonWithTranslationAsync answer; the rest default.</summary>
        public class FakePerson : DispatchProxy
        {
            private Calls _calls = new();

            public static IPersonService Create(Calls calls)
            {
                var proxy = Create<IPersonService, FakePerson>();
                ((FakePerson)(object)proxy)._calls = calls;
                return proxy;
            }

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                switch (method!.Name)
                {
                    case nameof(IPersonService.GetSelfAsync):
                        return Task.FromResult<PersonDirectoryDto?>(new PersonDirectoryDto());
                    case nameof(IPersonService.CreatePersonWithTranslationAsync):
                        Interlocked.Increment(ref _calls.Create);
                        return Task.FromResult(new PersonDto());
                }
                var type = method.ReturnType;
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
