using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace KSS.Api.Authorization
{
    /// <summary>
    /// Service-to-service authentication: an ES256 JWT signed by the calling service with its
    /// private key and verified here with public keys only, chosen by the token's kid. Read from
    /// the "ServiceAuth" configuration section. While Enabled is false nothing changes: the
    /// scheme is registered but no route requires it.
    /// </summary>
    public sealed class ServiceAuthOptions
    {
        public const string Scheme = "ServiceToken";
        public const string Section = "ServiceAuth";

        public bool Enabled { get; init; }
        public string Issuer { get; init; } = string.Empty;
        public string Audience { get; init; } = string.Empty;
        public int ClockSkewSeconds { get; init; } = 30;
        public int MaxLifetimeSeconds { get; init; } = 300;

        /// <summary>kid -> public key. Built from ServiceAuth:PublicKeys:&lt;kid&gt; (PEM).</summary>
        public IReadOnlyDictionary<string, SecurityKey> PublicKeys { get; init; } = new Dictionary<string, SecurityKey>();

        /// <summary>
        /// Reads and checks the section. When enabled, a missing issuer, audience or public key is
        /// a startup failure, so a misconfiguration can never silently switch the check off.
        /// </summary>
        public static ServiceAuthOptions FromConfiguration(IConfiguration configuration)
        {
            var section = configuration.GetSection(Section);
            var keys = new Dictionary<string, SecurityKey>(StringComparer.Ordinal);
            foreach (var entry in section.GetSection("PublicKeys").GetChildren())
            {
                if (string.IsNullOrWhiteSpace(entry.Value)) continue;
                var ecdsa = ECDsa.Create();
                ecdsa.ImportFromPem(entry.Value);
                keys[entry.Key] = new ECDsaSecurityKey(ecdsa) { KeyId = entry.Key };
            }

            var options = new ServiceAuthOptions
            {
                Enabled = section.GetValue<bool>("Enabled"),
                Issuer = section["Issuer"] ?? string.Empty,
                Audience = section["Audience"] ?? string.Empty,
                ClockSkewSeconds = section.GetValue("ClockSkewSeconds", 30),
                MaxLifetimeSeconds = section.GetValue("MaxLifetimeSeconds", 300),
                PublicKeys = keys,
            };

            if (options.Enabled)
            {
                if (keys.Count == 0)
                    throw new InvalidOperationException("ServiceAuth is enabled but no public keys are configured (ServiceAuth:PublicKeys:<kid>).");
                if (string.IsNullOrWhiteSpace(options.Issuer) || string.IsNullOrWhiteSpace(options.Audience))
                    throw new InvalidOperationException("ServiceAuth is enabled but ServiceAuth:Issuer or ServiceAuth:Audience is empty.");
            }
            return options;
        }

        /// <summary>The validation rules of the service scheme: ES256 only, kid-selected key, exact iss/aud, bounded lifetime.</summary>
        public TokenValidationParameters ValidationParameters()
        {
            var skew = TimeSpan.FromSeconds(ClockSkewSeconds);
            var maxLifetime = TimeSpan.FromSeconds(MaxLifetimeSeconds);
            return new TokenValidationParameters
            {
                ValidAlgorithms = new[] { SecurityAlgorithms.EcdsaSha256 },
                ValidateIssuerSigningKey = true,
                TryAllIssuerSigningKeys = false,
                IssuerSigningKeyResolver = (_, _, kid, _) =>
                    kid != null && PublicKeys.TryGetValue(kid, out var key) ? new[] { key } : Array.Empty<SecurityKey>(),
                ValidateIssuer = true,
                ValidIssuer = Issuer,
                ValidateAudience = true,
                ValidAudience = Audience,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ClockSkew = skew,
                LifetimeValidator = (notBefore, expires, token, _) =>
                {
                    var now = DateTime.UtcNow;
                    if (expires is not DateTime exp) throw new SecurityTokenNoExpirationException("no-exp");
                    if (exp.ToUniversalTime() < now - skew) throw new SecurityTokenExpiredException("expired") { Expires = exp };
                    if (notBefore is DateTime nbf && nbf.ToUniversalTime() > now + skew) throw new SecurityTokenNotYetValidException("not-yet-valid");
                    var issuedAt = token switch
                    {
                        JsonWebToken j => j.IssuedAt,
                        JwtSecurityToken t => t.IssuedAt,
                        _ => DateTime.MinValue,
                    };
                    if (issuedAt == DateTime.MinValue || exp.ToUniversalTime() - issuedAt.ToUniversalTime() > maxLifetime)
                        throw new SecurityTokenInvalidLifetimeException("lifetime");
                    return true;
                },
            };
        }

        /// <summary>A short, fixed reason for the refusal log. Never contains the token.</summary>
        public static string ReasonOf(AuthenticateResult result) => result.None ? "no-token" : result.Failure switch
        {
            SecurityTokenSignatureKeyNotFoundException => "unknown-kid",
            SecurityTokenInvalidAudienceException => "bad-aud",
            SecurityTokenInvalidIssuerException => "bad-iss",
            SecurityTokenExpiredException => "expired",
            SecurityTokenInvalidLifetimeException or SecurityTokenNoExpirationException or SecurityTokenNotYetValidException => "lifetime",
            SecurityTokenInvalidAlgorithmException => "bad-alg",
            SecurityTokenInvalidSignatureException => "bad-signature",
            _ => "invalid",
        };
    }

    public static class ServiceAuthExtensions
    {
        /// <summary>Registers the "ServiceToken" bearer scheme next to the user scheme. It is never the default.</summary>
        public static AuthenticationBuilder AddServiceToken(this AuthenticationBuilder builder, ServiceAuthOptions options) =>
            builder.AddJwtBearer(ServiceAuthOptions.Scheme, o =>
            {
                o.RequireHttpsMetadata = false;
                o.SaveToken = false;
                o.MapInboundClaims = false;
                o.TokenValidationParameters = options.ValidationParameters();
            });
    }
}
