using System.Data;
using System.Security.Cryptography;
using System.Text;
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
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Labels;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api/auth")]
[AllowAuthenticatedSelf]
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
    public sealed record RegisterRequest(
        string Username,
        string? DisplayName,
        string? Email,
        string Password,
        string? InviteCode = null);
    public sealed record CompleteSetupRequest(
        string Username,
        string? DisplayName,
        string? Email,
        string Password,
        string? WorkspaceName,
        SignupPolicy LocalRegistrationPolicy = SignupPolicy.Disabled,
        SignupPolicy OidcSignupPolicy = SignupPolicy.Disabled,
        string? SetupToken = null);
    public sealed record RefreshRequest(string RefreshToken);
    public sealed record LogoutRequest(string? RefreshToken);
    public sealed record UpdatePasswordRequest(string? CurrentPassword, string NewPassword);
    public sealed record UpdateMyProfileRequest(
        string? DisplayName = null,
        string? Username = null,
        string? Email = null,
        bool ClearEmail = false);

    public sealed record AuthUserDto(
        Guid PrincipalId,
        string Username,
        string DisplayName,
        string? Email,
        PrincipalKind Kind,
        bool IsInstanceAdmin,
        bool HasPassword);

    /// <param name="CoAuthorName">仅在 CLI PKCE 授权兑换端点（POST /api/auth/cli/token）填充，其余登录/刷新端点恒为 null。</param>
    public sealed record AuthSessionResponse(
        string AccessToken,
        DateTimeOffset AccessExpiresAt,
        string RefreshToken,
        DateTimeOffset RefreshExpiresAt,
        AuthUserDto User,
        string? CoAuthorName = null);

    public sealed record OidcProviderSummaryDto(
        string Key,
        string DisplayName);

    public sealed record AuthConfigResponse(
        SignupPolicy LocalRegistrationPolicy,
        SignupPolicy OidcSignupPolicy,
        bool DevMockEnabled,
        IReadOnlyList<OidcProviderSummaryDto> OidcProviders,
        bool NeedsSetup = false,
        bool SetupTokenRequired = false);

    public sealed record UpdatePasswordResponse(bool HasPassword);

    [AllowAnonymous]
    [HttpGet("config")]
    [EndpointName("getAuthConfig")]
    [ProducesResponseType<AuthConfigResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AuthConfigResponse>> GetConfig(CancellationToken ct)
    {
        var settings = await settingsService.GetSnapshotAsync(ct);
        var opts = authOptions.Value;
        var needsSetup = !await db.Users.AsNoTracking().AnyAsync(u => u.Kind == PrincipalKind.Human, ct);
        var setupTokenRequired = needsSetup && !string.IsNullOrWhiteSpace(opts.SetupToken);

        var providers = opts.Oidc.Providers
            .Where(p => p.Enabled && !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Authority))
            .Select(p => new OidcProviderSummaryDto(
                p.Key.Trim().ToLowerInvariant(),
                string.IsNullOrWhiteSpace(p.DisplayName) ? p.Key.Trim() : p.DisplayName.Trim()))
            .ToArray();

        return Ok(new AuthConfigResponse(
            settings.LocalRegistrationPolicy,
            settings.OidcSignupPolicy,
            environment.IsDevelopment() && opts.DevMock.Enabled,
            providers,
            needsSetup,
            setupTokenRequired));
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
    [HttpPost("setup")]
    [EndpointName("completeInstanceSetup")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthSessionResponse>> CompleteSetup(
        [FromBody] CompleteSetupRequest req,
        CancellationToken ct)
    {
        if (await db.Users.AsNoTracking().AnyAsync(u => u.Kind == PrincipalKind.Human, ct))
        {
            return Conflict(new ApiErrorResponse("already_initialized", "实例已完成初始化，无法重复执行开箱引导。"));
        }

        var expectedToken = authOptions.Value.SetupToken?.Trim();
        if (!string.IsNullOrWhiteSpace(expectedToken))
        {
            var providedToken = (req.SetupToken ?? string.Empty).Trim();
            var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expectedToken));
            var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedToken));
            if (!CryptographicOperations.FixedTimeEquals(providedHash, expectedHash))
            {
                return StatusCode(
                    StatusCodes.Status403Forbidden,
                    new ApiErrorResponse("invalid_setup_token", "初始化口令不正确。"));
            }
        }

        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new ApiErrorResponse("invalid_username", "用户名不能为空。"));
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (username.Length is < 1 or > 64 || username.Any(char.IsWhiteSpace))
        {
            return BadRequest(new ApiErrorResponse("invalid_username", "用户名长度须为 1–64 且不能包含空白字符。"));
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && (email.Length > 254 || !email.Contains('@')))
        {
            return BadRequest(new ApiErrorResponse("invalid_email", "邮箱格式不正确。"));
        }

        var pwdError = passwordService.ValidateNewPassword(req.Password);
        if (pwdError is not null)
        {
            return BadRequest(new ApiErrorResponse("weak_password", pwdError));
        }

        var workspaceName = string.IsNullOrWhiteSpace(req.WorkspaceName)
            ? null
            : req.WorkspaceName.Trim();
        if (workspaceName is not null && workspaceName.Length > 120)
        {
            return BadRequest(new ApiErrorResponse("invalid_workspace_name", "工作空间名称长度不能超过 120。"));
        }

        var displayName = string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim();

        await settingsService.EnsureSettingsRowAsync(ct);

        Principal principal;
        UserProfile profile;
        var now = timeProvider.GetUtcNow();

        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            // 通过单例配置行排他锁串行化并发初始化，防止首个管理员被抢注
            var settingsRow = await db.InstanceSettings
                .FromSqlInterpolated($"SELECT * FROM issues.instance_settings WHERE id = 1 FOR UPDATE")
                .FirstAsync(ct);

            if (await db.Users.AnyAsync(u => u.Kind == PrincipalKind.Human, ct))
            {
                return Conflict(new ApiErrorResponse("already_initialized", "实例已完成初始化，无法重复执行开箱引导。"));
            }

            if (await db.Users.AnyAsync(u => u.Username == username, ct))
            {
                return Conflict(new ApiErrorResponse("username_already_exists", $"用户名 '{username}' 已被使用。"));
            }

            if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
            {
                return Conflict(new ApiErrorResponse("email_already_exists", $"邮箱 '{email}' 已被使用。"));
            }

            principal = await userProvisioningService.CreateHumanUserAsync(
                username,
                displayName,
                email,
                req.Password,
                isInstanceAdmin: true,
                workspaceNameOverride: workspaceName,
                ct: ct);
            profile = principal.UserProfile!;

            settingsRow.LocalRegistrationPolicy = req.LocalRegistrationPolicy;
            settingsRow.OidcSignupPolicy = req.OidcSignupPolicy;
            settingsRow.UpdatedAt = now;
            settingsRow.UpdatedByPrincipalId = principal.Id;

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var session = await BuildSessionResponseAsync(principal, profile, ct);
        return StatusCode(StatusCodes.Status201Created, session);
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
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Kind == PrincipalKind.Human, ct))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiErrorResponse("setup_required", "实例尚未完成初始化，请先通过开箱引导创建首个管理员账号。"));
        }

        var settings = await settingsService.GetSnapshotAsync(ct);
        if (settings.LocalRegistrationPolicy == SignupPolicy.Disabled)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ApiErrorResponse("registration_disabled", "当前实例未开放本地自助注册，请联系管理员。"));
        }

        if (settings.LocalRegistrationPolicy == SignupPolicy.InviteOnly && string.IsNullOrWhiteSpace(req.InviteCode))
        {
            return BadRequest(new ApiErrorResponse("invite_code_required", "当前实例仅支持凭邀请码注册，请输入邀请码。"));
        }

        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new ApiErrorResponse("invalid_username", "用户名不能为空。"));
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (!UserProvisioningService.IsValidUsername(username))
        {
            return BadRequest(new ApiErrorResponse("invalid_username", "用户名须为 2–32 位小写字母、数字、点、下划线或连字符，且以字母或数字开头。"));
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && !UserProvisioningService.IsValidEmail(email))
        {
            return BadRequest(new ApiErrorResponse("invalid_email", "邮箱格式不正确。"));
        }

        var pwdError = passwordService.ValidateNewPassword(req.Password);
        if (pwdError is not null)
        {
            return BadRequest(new ApiErrorResponse("weak_password", pwdError));
        }

        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new ApiErrorResponse("username_already_exists", $"用户名 '{username}' 已被使用。"));
        }

        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return Conflict(new ApiErrorResponse("email_already_exists", $"邮箱 '{email}' 已被使用。"));
        }

        var displayName = string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim();
        Principal principal;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct))
        {
            if (settings.LocalRegistrationPolicy == SignupPolicy.InviteOnly)
            {
                var inviteResult = await settingsService.TryConsumeInviteCodeAsync(req.InviteCode, ct);
                if (!inviteResult.Succeeded)
                {
                    return BadRequest(new ApiErrorResponse(
                        inviteResult.ErrorCode ?? "invalid_invite_code",
                        inviteResult.ErrorMessage ?? "邀请码无效。"));
                }
            }

            try
            {
                principal = await userProvisioningService.CreateHumanUserAsync(
                    username,
                    displayName,
                    email,
                    req.Password,
                    isInstanceAdmin: false,
                    ct: ct);
            }
            catch (DbUpdateException ex) when (UserProvisioningService.TryMapUserUniqueViolation(ex, out var code, out var message))
            {
                return Conflict(new ApiErrorResponse(code, message));
            }

            await tx.CommitAsync(ct);
        }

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

    [HttpPatch("me")]
    [EndpointName("updateMyProfile")]
    [ProducesResponseType<AuthUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthUserDto>> UpdateMyProfile([FromBody] UpdateMyProfileRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var user = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.PrincipalId == current.PrincipalId, ct);

        if (user?.Principal is null)
        {
            return NotFound(new ApiErrorResponse("user_not_found", "未找到当前用户。"));
        }

        if (req.DisplayName is not null)
        {
            var nextDisplayName = req.DisplayName.Trim();
            if (string.IsNullOrWhiteSpace(nextDisplayName) || nextDisplayName.Length > 120)
            {
                return BadRequest(new ApiErrorResponse("invalid_display_name", "显示名称不能为空且长度不能超过 120 个字符。"));
            }
            user.Principal.DisplayName = nextDisplayName;
        }

        if (req.Username is not null)
        {
            var nextUsername = UserProvisioningService.NormalizeUsername(req.Username);
            if (!UserProvisioningService.IsValidUsername(nextUsername))
            {
                return BadRequest(new ApiErrorResponse("invalid_username", "用户名须为 2–32 位小写字母、数字、点、下划线或连字符，且以字母或数字开头。"));
            }

            if (!string.Equals(user.Username, nextUsername, StringComparison.Ordinal))
            {
                if (await db.Users.AnyAsync(u => u.Username == nextUsername && u.PrincipalId != user.PrincipalId, ct))
                {
                    return Conflict(new ApiErrorResponse("username_already_exists", $"用户名 '{nextUsername}' 已被使用。"));
                }
                user.Username = nextUsername;
            }
        }

        if (req.ClearEmail)
        {
            user.Email = null;
        }
        else if (req.Email is not null)
        {
            var nextEmail = UserProvisioningService.NormalizeEmail(req.Email);
            if (nextEmail is null)
            {
                user.Email = null;
            }
            else
            {
                if (!UserProvisioningService.IsValidEmail(nextEmail))
                {
                    return BadRequest(new ApiErrorResponse("invalid_email", "邮箱格式不正确。"));
                }

                if (!string.Equals(user.Email, nextEmail, StringComparison.Ordinal))
                {
                    if (await db.Users.AnyAsync(u => u.Email == nextEmail && u.PrincipalId != user.PrincipalId, ct))
                    {
                        return Conflict(new ApiErrorResponse("email_already_exists", $"邮箱 '{nextEmail}' 已被使用。"));
                    }
                    user.Email = nextEmail;
                }
            }
        }

        user.UpdatedAt = timeProvider.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (UserProvisioningService.TryMapUserUniqueViolation(ex, out var code, out var message))
        {
            return Conflict(new ApiErrorResponse(code, message));
        }

        return Ok(ToUserDto(user.Principal, user));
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
