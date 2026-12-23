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

    public sealed record OidcProviderSummaryDto(
        string Key,
        string DisplayName);

    public sealed record AuthConfigResponse(
        bool AllowLocalRegistration,
        bool AllowOidcCreateUser,
        bool DevMockEnabled,
        IReadOnlyList<OidcProviderSummaryDto> OidcProviders);

    public sealed record UpdatePasswordResponse(bool HasPassword);

    [AllowAnonymous]
    [HttpGet("config")]
    [EndpointName("getAuthConfig")]
    [ProducesResponseType<AuthConfigResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AuthConfigResponse>> GetConfig(CancellationToken ct)
    {
        var settings = await settingsService.GetSnapshotAsync(ct);
        var opts = authOptions.Value;

        var providers = opts.Oidc.Providers
            .Where(p => p.Enabled && !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Authority))
            .Select(p => new OidcProviderSummaryDto(
                p.Key.Trim().ToLowerInvariant(),
                string.IsNullOrWhiteSpace(p.DisplayName) ? p.Key.Trim() : p.DisplayName.Trim()))
            .ToArray();

        return Ok(new AuthConfigResponse(
            settings.AllowLocalRegistration,
            settings.AllowOidcCreateUser,
            environment.IsDevelopment() && opts.DevMock.Enabled,
            providers));
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EndpointName("loginSession")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AuthSessionResponse>> Login([FromBody] LoginRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Login) || string.IsNullOrEmpty(req.Password))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "请输入账号和密码。"));
        }

        var login = req.Login.Trim().ToLowerInvariant();
        var user = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.Username == login || (u.Email != null && u.Email == login), ct);

        if (user?.Principal is null || string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            return Unauthorized(new ApiErrorResponse("invalid_credentials", "账号或密码错误。"));
        }

        if (!passwordService.Verify(user, req.Password))
        {
            return Unauthorized(new ApiErrorResponse("invalid_credentials", "账号或密码错误。"));
        }

        if (user.IsDisabled)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse("user_disabled", "该账号已被停用。"));
        }

        var session = await BuildSessionResponseAsync(user.Principal, user, ct);
        return Ok(session);
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [EndpointName("registerAccount")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthSessionResponse>> Register([FromBody] RegisterRequest req, CancellationToken ct)
    {
        var settings = await settingsService.GetSnapshotAsync(ct);
        if (!settings.AllowLocalRegistration)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiErrorResponse("registration_disabled", "当前实例未开放本地自助注册，请联系管理员。"));
        }

        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new ApiErrorResponse("invalid_username", "用户名不能为空。"));
        }

        var pwdError = passwordService.ValidateNewPassword(req.Password);
        if (pwdError is not null)
        {
            return BadRequest(new ApiErrorResponse("weak_password", pwdError));
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new ApiErrorResponse("username_taken", $"用户名 '{username}' 已被使用。"));
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return Conflict(new ApiErrorResponse("email_taken", $"邮箱 '{email}' 已被使用。"));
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
        return StatusCode(StatusCodes.Status201Created, session);
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [EndpointName("refreshSession")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthSessionResponse>> Refresh([FromBody] RefreshRequest req, CancellationToken ct)
    {
        var result = await refreshTokenService.RotateAsync(
            req.RefreshToken,
            Request.Headers.UserAgent.FirstOrDefault(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);

        if (!result.Succeeded || result.Principal is null || result.UserProfile is null || result.NextRefreshToken is null)
        {
            return Unauthorized(new ApiErrorResponse(
                result.ErrorCode ?? "refresh_token_invalid",
                result.ErrorMessage ?? "刷新登录状态失败，请重新登录。"));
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
    [EndpointName("logoutAllSessions")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        await refreshTokenService.RevokeAllForPrincipalAsync(current.PrincipalId, "logout_all", ct);
        return NoContent();
    }

    [HttpGet("sessions")]
    [EndpointName("listAuthSessions")]
    [ProducesResponseType<IReadOnlyList<ActiveSessionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<ActiveSessionDto>>> ListSessions(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var sessions = await refreshTokenService.ListActiveSessionsAsync(current.PrincipalId, ct);
        return Ok(sessions);
    }

    [HttpDelete("sessions/{familyId:guid}")]
    [EndpointName("revokeAuthSession")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeSession(Guid familyId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var revoked = await refreshTokenService.RevokeFamilyByIdAsync(current.PrincipalId, familyId, "session_revoked", ct);
        if (!revoked)
        {
            return NotFound(new ApiErrorResponse("session_not_found", "未找到对应会话。"));
        }

        return NoContent();
    }

    [HttpPost("password")]
    [EndpointName("updatePassword")]
    [ProducesResponseType<UpdatePasswordResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UpdatePasswordResponse>> UpdatePassword([FromBody] UpdatePasswordRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var pwdError = passwordService.ValidateNewPassword(req.NewPassword);
        if (pwdError is not null)
        {
            return BadRequest(new ApiErrorResponse("weak_password", pwdError));
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.PrincipalId == current.PrincipalId, ct);
        if (user is null)
        {
            return NotFound(new ApiErrorResponse("user_not_found", "未找到当前用户。"));
        }

        if (!string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            if (string.IsNullOrEmpty(req.CurrentPassword) || !passwordService.Verify(user, req.CurrentPassword))
            {
                return Unauthorized(new ApiErrorResponse("invalid_current_password", "当前密码不正确。"));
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

        return Ok(new UpdatePasswordResponse(HasPassword: true));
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
