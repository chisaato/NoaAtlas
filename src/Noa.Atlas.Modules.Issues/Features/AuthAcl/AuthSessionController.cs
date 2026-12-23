using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api/auth")]
public sealed class AuthSessionController(
    IssuesDbContext db,
    PasswordService passwordService,
    JwtTokenService jwtTokenService,
    RefreshTokenService refreshTokenService,
    UserProvisioningService userProvisioningService,
    InstanceSettingsService settingsService,
    ICurrentPrincipalAccessor principalAccessor,
    IOptions<AuthOptions> authOptions,
    IHostEnvironment environment,
    TimeProvider timeProvider) : ControllerBase
{
    public sealed record LoginRequest(string Login, string Password);
    public sealed record RegisterRequest(string Username, string? DisplayName, string? Email, string Password);
    public sealed record RefreshRequest(string RefreshToken);
    public sealed record LogoutRequest(string? RefreshToken);
    public sealed record UpdatePasswordRequest(string? CurrentPassword, string NewPassword);

    public sealed record AuthUserDto(
        Guid PrincipalId,
        string Username,
        string DisplayName,
        string? Email,
        PrincipalKind Kind,
        bool IsInstanceAdmin,
        bool HasPassword);

    public sealed record AuthSessionResponse(
        string AccessToken,
        DateTimeOffset AccessExpiresAt,
        string RefreshToken,
        DateTimeOffset RefreshExpiresAt,
        AuthUserDto User);

    [AllowAnonymous]
    [HttpGet("config")]
    public async Task<IActionResult> GetConfig(CancellationToken ct)
    {
        var settings = await settingsService.GetSnapshotAsync(ct);
        var opts = authOptions.Value;

        var providers = opts.Oidc.Providers
            .Where(p => p.Enabled && !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Authority))
            .Select(p => new
            {
                key = p.Key.Trim().ToLowerInvariant(),
                displayName = string.IsNullOrWhiteSpace(p.DisplayName) ? p.Key.Trim() : p.DisplayName.Trim()
            })
            .ToArray();

        return Ok(new
        {
            allowLocalRegistration = settings.AllowLocalRegistration,
            allowOidcCreateUser = settings.AllowOidcCreateUser,
            devMockEnabled = environment.IsDevelopment() && opts.DevMock.Enabled,
            oidcProviders = providers
        });
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Login) || string.IsNullOrEmpty(req.Password))
        {
            return BadRequest(new { code = "invalid_request", error = "请输入账号和密码。" });
        }

        var login = req.Login.Trim().ToLowerInvariant();
        var user = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.Username == login || (u.Email != null && u.Email == login), ct);

        if (user?.Principal is null || string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            return Unauthorized(new { code = "invalid_credentials", error = "账号或密码错误。" });
        }

        if (!passwordService.Verify(user, req.Password))
        {
            return Unauthorized(new { code = "invalid_credentials", error = "账号或密码错误。" });
        }

        if (user.IsDisabled)
        {
            return StatusCode(403, new { code = "user_disabled", error = "该账号已被停用。" });
        }

        var session = await BuildSessionResponseAsync(user.Principal, user, ct);
        return Ok(session);
    }

    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest req, CancellationToken ct)
    {
        var settings = await settingsService.GetSnapshotAsync(ct);
        if (!settings.AllowLocalRegistration)
        {
            return StatusCode(403, new
            {
                code = "registration_disabled",
                error = "当前实例未开放本地自助注册，请联系管理员。"
            });
        }

        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new { code = "invalid_username", error = "用户名不能为空。" });
        }

        var pwdError = passwordService.ValidateNewPassword(req.Password);
        if (pwdError is not null)
        {
            return BadRequest(new { code = "weak_password", error = pwdError });
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new { code = "username_taken", error = $"用户名 '{username}' 已被使用。" });
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return Conflict(new { code = "email_taken", error = $"邮箱 '{email}' 已被使用。" });
        }

        var displayName = string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim();
        var principal = await userProvisioningService.CreateHumanUserAsync(
            username,
            displayName,
            email,
            req.Password,
            isInstanceAdmin: false,
            ct);

        var session = await BuildSessionResponseAsync(principal, principal.UserProfile!, ct);
        return StatusCode(201, session);
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [EndpointName("refreshSession")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh([FromBody] RefreshRequest req, CancellationToken ct)
    {
        var result = await refreshTokenService.RotateAsync(
            req.RefreshToken,
            Request.Headers.UserAgent.FirstOrDefault(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);

        if (!result.Succeeded || result.Principal is null || result.UserProfile is null || result.NextRefreshToken is null)
        {
            return Unauthorized(new
            {
                code = result.ErrorCode ?? "refresh_token_invalid",
                error = result.ErrorMessage ?? "刷新登录状态失败，请重新登录。"
            });
        }

        var access = jwtTokenService.Issue(result.Principal, result.UserProfile, result.NextRefreshToken.FamilyId);
        return Ok(new AuthSessionResponse(
            access.Token,
            access.ExpiresAt,
            result.NextRefreshToken.Token,
            result.NextRefreshToken.ExpiresAt,
            ToUserDto(result.Principal, result.UserProfile)));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [EndpointName("logoutSession")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest? req, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req?.RefreshToken))
        {
            await refreshTokenService.RevokeFamilyByTokenAsync(req.RefreshToken, "logout", ct);
        }

        return NoContent();
    }

    [HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        await refreshTokenService.RevokeAllForPrincipalAsync(current.PrincipalId, "logout_all", ct);
        return NoContent();
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> ListSessions(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var sessions = await refreshTokenService.ListActiveSessionsAsync(current.PrincipalId, ct);
        return Ok(sessions);
    }

    [HttpDelete("sessions/{familyId:guid}")]
    public async Task<IActionResult> RevokeSession(Guid familyId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var revoked = await refreshTokenService.RevokeFamilyByIdAsync(current.PrincipalId, familyId, "session_revoked", ct);
        if (!revoked)
        {
            return NotFound(new { code = "session_not_found", error = "未找到对应会话。" });
        }

        return NoContent();
    }

    [HttpPost("password")]
    public async Task<IActionResult> UpdatePassword([FromBody] UpdatePasswordRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var pwdError = passwordService.ValidateNewPassword(req.NewPassword);
        if (pwdError is not null)
        {
            return BadRequest(new { code = "weak_password", error = pwdError });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.PrincipalId == current.PrincipalId, ct);
        if (user is null)
        {
            return NotFound(new { code = "user_not_found", error = "未找到当前用户。" });
        }

        if (!string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            if (string.IsNullOrEmpty(req.CurrentPassword) || !passwordService.Verify(user, req.CurrentPassword))
            {
                return Unauthorized(new { code = "invalid_current_password", error = "当前密码不正确。" });
            }
        }

        user.PasswordHash = passwordService.Hash(user, req.NewPassword);
        user.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        Guid? currentFamilyId = Guid.TryParse(User.FindFirst("family_id")?.Value, out var parsedFamilyId)
            ? parsedFamilyId
            : null;
        await refreshTokenService.RevokeAllForPrincipalAsync(
            current.PrincipalId,
            "password_changed",
            ct,
            exceptFamilyId: currentFamilyId);

        return Ok(new { hasPassword = true });
    }

    internal async Task<AuthSessionResponse> BuildSessionResponseAsync(
        Principal principal,
        UserProfile profile,
        CancellationToken ct)
    {
        var refresh = await refreshTokenService.IssueFamilyAsync(
            principal.Id,
            Request.Headers.UserAgent.FirstOrDefault(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);
        var access = jwtTokenService.Issue(principal, profile, refresh.FamilyId);

        return new AuthSessionResponse(
            access.Token,
            access.ExpiresAt,
            refresh.Token,
            refresh.ExpiresAt,
            ToUserDto(principal, profile));
    }

    internal static AuthUserDto ToUserDto(Principal principal, UserProfile profile) => new(
        principal.Id,
        profile.Username,
        principal.DisplayName,
        profile.Email,
        profile.Kind,
        profile.IsInstanceAdmin,
        !string.IsNullOrWhiteSpace(profile.PasswordHash));
}
