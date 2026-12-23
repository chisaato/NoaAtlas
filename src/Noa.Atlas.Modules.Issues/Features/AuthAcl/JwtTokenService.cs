using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed record IssuedAccessToken(
    string Token,
    DateTimeOffset ExpiresAt,
    string KeyId);

public sealed record ValidatedAccessToken(
    Guid PrincipalId,
    string JwtId,
    bool IsInstanceAdminClaim,
    Guid? FamilyId = null);

public sealed class JwtTokenService(
    JwtSigningKeyProvider keyProvider,
    IOptions<AuthOptions> options,
    TimeProvider timeProvider)
{
    private readonly JsonWebTokenHandler _handler = new();

    public IssuedAccessToken Issue(Principal principal, UserProfile profile, Guid? familyId = null)
    {
        var jwtOpts = options.Value.Jwt;
        var now = timeProvider.GetUtcNow();
        var minutes = Math.Clamp(jwtOpts.AccessTokenMinutes, 1, 24 * 60);
        var expiresAt = now.AddMinutes(minutes);

        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = principal.Id.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.CreateVersion7().ToString(),
            [JwtRegisteredClaimNames.Iat] = now.ToUnixTimeSeconds(),
            [JwtRegisteredClaimNames.Name] = principal.DisplayName,
            [JwtRegisteredClaimNames.PreferredUsername] = profile.Username,
            ["kind"] = profile.Kind.ToString(),
            ["is_admin"] = profile.IsInstanceAdmin ? "true" : "false"
        };

        if (familyId.HasValue)
        {
            claims["family_id"] = familyId.Value.ToString();
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwtOpts.Issuer,
            Audience = jwtOpts.Audience,
            Claims = claims,
            NotBefore = now.UtcDateTime.AddSeconds(-5),
            IssuedAt = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                keyProvider.ActiveKey,
                SecurityAlgorithms.HmacSha256)
        };

        var token = _handler.CreateToken(descriptor);
        return new IssuedAccessToken(token, expiresAt, keyProvider.ActiveKeyId);
    }

    public async Task<ValidatedAccessToken?> ValidateAsync(string rawToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var jwtOpts = options.Value.Jwt;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var validationParams = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = keyProvider.ValidationKeys,
            ValidateIssuer = true,
            ValidIssuer = jwtOpts.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOpts.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(5),
            LifetimeValidator = (notBefore, expires, _, parameters) =>
            {
                var skew = parameters.ClockSkew;
                if (expires is null)
                {
                    return false;
                }

                if (notBefore.HasValue && now + skew < notBefore.Value)
                {
                    return false;
                }

                return now - skew <= expires.Value;
            }
        };

        ct.ThrowIfCancellationRequested();
        var result = await _handler.ValidateTokenAsync(rawToken.Trim(), validationParams);
        if (!result.IsValid || result.ClaimsIdentity is null)
        {
            return null;
        }

        var sub = result.ClaimsIdentity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? result.ClaimsIdentity.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(sub, out var principalId))
        {
            return null;
        }

        var jti = result.ClaimsIdentity.FindFirst(JwtRegisteredClaimNames.Jti)?.Value ?? string.Empty;
        var isAdmin = string.Equals(
            result.ClaimsIdentity.FindFirst("is_admin")?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);

        Guid? familyId = null;
        var rawFamilyId = result.ClaimsIdentity.FindFirst("family_id")?.Value;
        if (Guid.TryParse(rawFamilyId, out var parsedFamilyId))
        {
            familyId = parsedFamilyId;
        }

        return new ValidatedAccessToken(principalId, jti, isAdmin, familyId);
    }
}
