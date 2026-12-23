using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class NoaAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IssuesDbContext db,
    JwtTokenService jwtTokenService,
    IOptions<AuthOptions> authOptions,
    IWebHostEnvironment environment,
    TimeProvider timeProvider)
    : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var ct = Context.RequestAborted;
        var bearerToken = ExtractBearerToken(Request);

        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            if (bearerToken.StartsWith(NoaAuthDefaults.PatPrefix, StringComparison.Ordinal))
            {
                return await AuthenticatePatAsync(bearerToken, ct);
            }

            return await AuthenticateJwtAsync(bearerToken, ct);
        }

        if (Request.Headers.TryGetValue("X-Api-Key", out var apiKeyHeader))
        {
            var apiKey = apiKeyHeader.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                return await AuthenticatePatAsync(apiKey, ct);
            }
        }

        // DevMock 必须同时满足 Development 环境且显式配置开关开启，且绝不隐式兜底默认用户
        if (environment.IsDevelopment() && authOptions.Value.DevMock.Enabled &&
            Request.Headers.TryGetValue("X-Principal-Id", out var headerPrincipalId) &&
            Guid.TryParse(headerPrincipalId.FirstOrDefault(), out var requestedId))
        {
            var principal = await db.Principals
                .AsNoTracking()
                .Include(p => p.UserProfile)
                .FirstOrDefaultAsync(p => p.Id == requestedId, ct);

            if (principal is not null && principal.UserProfile?.IsDisabled != true)
            {
                return SuccessFromEntity(principal, isViaToken: false, authMethod: "dev_mock");
            }

            return AuthenticateResult.Fail("DevMock 指定的用户不存在或已停用。");
        }

        return AuthenticateResult.NoResult();
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        if (!Response.HasStarted)
        {
            Response.ContentType = "application/json; charset=utf-8";
            await Response.WriteAsJsonAsync(new
            {
                code = "unauthorized",
                error = "未认证或登录状态已过期，请重新登录。"
            }, Context.RequestAborted);
        }
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        if (!Response.HasStarted)
        {
            Response.ContentType = "application/json; charset=utf-8";
            await Response.WriteAsJsonAsync(new
            {
                code = "forbidden",
                error = "权限不足，无法执行该操作。"
            }, Context.RequestAborted);
        }
    }

    private async Task<AuthenticateResult> AuthenticateJwtAsync(string rawToken, CancellationToken ct)
    {
        var validated = await jwtTokenService.ValidateAsync(rawToken, ct);
        if (validated is null)
        {
            return AuthenticateResult.Fail("Access Token 无效或已过期。");
        }

        var principal = await db.Principals
            .AsNoTracking()
            .Include(p => p.UserProfile)
            .FirstOrDefaultAsync(p => p.Id == validated.PrincipalId, ct);

        if (principal?.UserProfile is null)
        {
            return AuthenticateResult.Fail("账号不存在。");
        }

        if (principal.UserProfile.IsDisabled)
        {
            return AuthenticateResult.Fail("账号已停用。");
        }

        // 若 Access Token 关联会话族，实时校验该会话族仍存在未吊销记录，确保吊销立即生效
        if (validated.FamilyId.HasValue)
        {
            var hasActiveFamily = await db.RefreshTokens
                .AsNoTracking()
                .AnyAsync(
                    t => t.FamilyId == validated.FamilyId.Value &&
                         t.PrincipalId == validated.PrincipalId &&
                         t.RevokedAt == null,
                    ct);

            if (!hasActiveFamily)
            {
                return AuthenticateResult.Fail("会话已吊销，请重新登录。");
            }
        }

        // 以数据库中的实时 IsInstanceAdmin / IsDisabled 为准，保证降级和停用即时生效
        return SuccessFromEntity(principal, isViaToken: false, authMethod: "jwt", familyId: validated.FamilyId);
    }

    private async Task<AuthenticateResult> AuthenticatePatAsync(string rawToken, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var hash = HttpCurrentPrincipalAccessor.HashToken(rawToken);
        var tokenRecord = await db.ApiTokens
            .Include(t => t.Principal!)
                .ThenInclude(p => p.UserProfile)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (tokenRecord?.Principal is null)
        {
            return AuthenticateResult.Fail("API Token 无效。");
        }

        if (tokenRecord.ExpiresAt.HasValue && tokenRecord.ExpiresAt.Value <= now)
        {
            return AuthenticateResult.Fail("API Token 已过期。");
        }

        if (tokenRecord.Principal.UserProfile?.IsDisabled == true)
        {
            return AuthenticateResult.Fail("API Token 所属账号已停用。");
        }

        tokenRecord.LastUsedAt = now;
        await db.SaveChangesAsync(ct);

        return SuccessFromEntity(tokenRecord.Principal, isViaToken: true, authMethod: "pat");
    }

    private AuthenticateResult SuccessFromEntity(
        Domain.Principal principal,
        bool isViaToken,
        string authMethod,
        Guid? familyId = null)
    {
        var profile = principal.UserProfile;
        var kind = profile?.Kind ?? PrincipalKind.Human;
        var isAdmin = profile?.IsInstanceAdmin ?? false;
        var hasPassword = !string.IsNullOrWhiteSpace(profile?.PasswordHash);

        var context = new PrincipalContext(
            principal.Id,
            principal.DisplayName,
            profile?.Username,
            profile?.Email,
            kind,
            isAdmin,
            hasPassword,
            isViaToken,
            authMethod);

        Context.Items[NoaAuthDefaults.PrincipalContextItemKey] = context;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, principal.Id.ToString()),
            new("sub", principal.Id.ToString()),
            new(ClaimTypes.Name, principal.DisplayName),
            new("kind", kind.ToString()),
            new("is_admin", isAdmin ? "true" : "false"),
            new("auth_method", authMethod)
        };

        if (familyId.HasValue)
        {
            claims.Add(new Claim("family_id", familyId.Value.ToString()));
        }

        if (!string.IsNullOrWhiteSpace(profile?.Username))
        {
            claims.Add(new Claim("preferred_username", profile.Username));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    private static string? ExtractBearerToken(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Authorization", out var auth))
        {
            return null;
        }

        var val = auth.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(val) &&
            val.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = val["Bearer ".Length..].Trim();
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }

        return null;
    }
}
