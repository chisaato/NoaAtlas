using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = AuthPolicies.InstanceAdmin)]
public sealed class AdminController(
    IssuesDbContext db,
    InstanceSettingsService settingsService,
    UserProvisioningService userProvisioningService,
    PasswordService passwordService,
    RefreshTokenService refreshTokenService,
    ICurrentPrincipalAccessor principalAccessor,
    IOptions<AuthOptions> authOptions,
    TimeProvider timeProvider) : ControllerBase
{
    public sealed record UpdateSettingsRequest(
        bool? AllowLocalRegistration,
        bool? AllowOidcCreateUser,
        string? DefaultRole,
        Dictionary<string, OidcProviderPolicy>? ProviderPolicies,
        WorkspaceOnboardingMode? WorkspaceOnboardingMode = null,
        Guid? DefaultSharedWorkspaceId = null);

    public sealed record AdminWorkspaceOptionDto(
        Guid Id,
        string Name,
        int MemberCount);

    public sealed record AdminCreateUserRequest(
        string Username,
        string? DisplayName,
        string? Email,
        string? Password = null,
        bool IsInstanceAdmin = false);

    public sealed record AdminUpdateUserRequest(
        string? DisplayName,
        bool? IsInstanceAdmin,
        bool? IsDisabled);

    public sealed record CreateInviteRequest(
        string? Note,
        int MaxUses = 1,
        int? ExpiresInDays = 7);

    public sealed record ConfiguredOidcProviderDto(
        string Key,
        string DisplayName,
        string Authority,
        string ClientId,
        string GroupsClaim,
        bool Enabled,
        OidcProviderPolicy Policy);

    public sealed record AdminSettingsResponse(
        bool AllowLocalRegistration,
        bool AllowOidcCreateUser,
        string DefaultRole,
        WorkspaceOnboardingMode WorkspaceOnboardingMode,
        Guid? DefaultSharedWorkspaceId,
        IReadOnlyList<AdminWorkspaceOptionDto> AvailableWorkspaces,
        Dictionary<string, OidcProviderPolicy> ProviderPolicies,
        IReadOnlyList<ConfiguredOidcProviderDto> ConfiguredProviders,
        DateTimeOffset UpdatedAt,
        Guid? UpdatedByPrincipalId);

    public sealed record AdminUserListItemResponse(
        Guid PrincipalId,
        string Username,
        string DisplayName,
        string? Email,
        PrincipalKind Kind,
        bool IsInstanceAdmin,
        bool IsDisabled,
        bool HasPassword,
        int ExternalIdentityCount,
        int ActiveSessionCount,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);

    public sealed record AdminCreatedUserResponse(
        Guid PrincipalId,
        string Username,
        string DisplayName,
        string? Email,
        PrincipalKind Kind,
        bool IsInstanceAdmin,
        bool IsDisabled,
        bool HasPassword);

    public sealed record AdminUpdatedUserResponse(
        Guid PrincipalId,
        string Username,
        string DisplayName,
        string? Email,
        PrincipalKind Kind,
        bool IsInstanceAdmin,
        bool IsDisabled,
        bool HasPassword,
        DateTimeOffset UpdatedAt);

    public sealed record AdminInviteItemResponse(
        Guid Id,
        string CodePrefix,
        string? Note,
        int MaxUses,
        int UsedCount,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? RevokedAt,
        DateTimeOffset CreatedAt);

    public sealed record AdminCreatedInviteResponse(
        Guid Id,
        string CodePrefix,
        string? Note,
        int MaxUses,
        int UsedCount,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? RevokedAt,
        DateTimeOffset CreatedAt,
        string PlainTextCode);

    [HttpGet("settings")]
    [EndpointName("getAdminSettings")]
    [ProducesResponseType<AdminSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AdminSettingsResponse>> GetSettings(CancellationToken ct)
    {
        var snapshot = await settingsService.GetSnapshotAsync(ct);
        return Ok(await BuildSettingsResponseAsync(snapshot, ct));
    }

    [HttpPatch("settings")]
    [EndpointName("updateAdminSettings")]
    [ProducesResponseType<AdminSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AdminSettingsResponse>> UpdateSettings([FromBody] UpdateSettingsRequest req, CancellationToken ct)
    {
        if (req.DefaultSharedWorkspaceId.HasValue)
        {
            var exists = await db.Workspaces
                .AsNoTracking()
                .AnyAsync(w => w.Id == req.DefaultSharedWorkspaceId.Value, ct);
            if (!exists)
            {
                return BadRequest(new ApiErrorResponse("invalid_default_shared_workspace", "指定的默认共享工作空间不存在。"));
            }
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var updated = await settingsService.UpdateAsync(
            req.AllowLocalRegistration,
            req.AllowOidcCreateUser,
            req.DefaultRole,
            req.WorkspaceOnboardingMode,
            req.DefaultSharedWorkspaceId,
            req.ProviderPolicies,
            current.PrincipalId,
            ct);

        return Ok(await BuildSettingsResponseAsync(updated, ct));
    }

    private async Task<AdminSettingsResponse> BuildSettingsResponseAsync(InstanceSettingsSnapshot snapshot, CancellationToken ct)
    {
        var availableWorkspaces = await db.Workspaces
            .AsNoTracking()
            .OrderBy(w => w.CreatedAt)
            .Select(w => new AdminWorkspaceOptionDto(w.Id, w.Name, w.Members.Count))
            .ToArrayAsync(ct);

        // 仅返回只读静态连接摘要，绝对不暴露 ClientSecret
        var configuredProviders = authOptions.Value.Oidc.Providers
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .Select(p =>
            {
                var key = p.Key.Trim().ToLowerInvariant();
                snapshot.ProviderPolicies.TryGetValue(key, out var policy);
                return new ConfiguredOidcProviderDto(
                    key,
                    string.IsNullOrWhiteSpace(p.DisplayName) ? p.Key.Trim() : p.DisplayName.Trim(),
                    p.Authority,
                    p.ClientId,
                    p.GroupsClaim,
                    p.Enabled,
                    policy ?? new OidcProviderPolicy(null, [], false));
            })
            .ToArray();

        return new AdminSettingsResponse(
            snapshot.AllowLocalRegistration,
            snapshot.AllowOidcCreateUser,
            snapshot.DefaultRole,
            snapshot.WorkspaceOnboardingMode,
            snapshot.DefaultSharedWorkspaceId,
            availableWorkspaces,
            snapshot.ProviderPolicies,
            configuredProviders,
            snapshot.UpdatedAt,
            snapshot.UpdatedByPrincipalId);
    }

    [HttpGet("users")]
    [EndpointName("listAdminUsers")]
    [ProducesResponseType<IReadOnlyList<AdminUserListItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<AdminUserListItemResponse>>> ListUsers(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var identityCounts = await db.ExternalIdentities
            .AsNoTracking()
            .GroupBy(x => x.PrincipalId)
            .Select(g => new { PrincipalId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PrincipalId, x => x.Count, ct);

        var sessionCounts = await db.RefreshTokens
            .AsNoTracking()
            .Where(t => t.RevokedAt == null && t.ConsumedAt == null && t.ExpiresAt > now)
            .GroupBy(t => t.PrincipalId)
            .Select(g => new { PrincipalId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PrincipalId, x => x.Count, ct);

        var users = await db.Users
            .AsNoTracking()
            .Include(u => u.Principal)
            .OrderByDescending(u => u.IsInstanceAdmin)
            .ThenBy(u => u.Username)
            .Select(u => new
            {
                u.PrincipalId,
                u.Username,
                DisplayName = u.Principal != null ? u.Principal.DisplayName : u.Username,
                u.Email,
                u.Kind,
                u.IsInstanceAdmin,
                u.IsDisabled,
                HasPassword = u.PasswordHash != null && u.PasswordHash != "",
                CreatedAt = u.Principal != null ? u.Principal.CreatedAt : u.UpdatedAt,
                u.UpdatedAt
            })
            .ToListAsync(ct);

        var items = users
            .Select(u => new AdminUserListItemResponse(
                u.PrincipalId,
                u.Username,
                u.DisplayName,
                u.Email,
                u.Kind,
                u.IsInstanceAdmin,
                u.IsDisabled,
                u.HasPassword,
                identityCounts.GetValueOrDefault(u.PrincipalId),
                sessionCounts.GetValueOrDefault(u.PrincipalId),
                u.CreatedAt,
                u.UpdatedAt))
            .ToArray();

        return Ok(items);
    }

    [HttpPost("users")]
    [EndpointName("createAdminUser")]
    [ProducesResponseType<AdminCreatedUserResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminCreatedUserResponse>> CreateUser([FromBody] AdminCreateUserRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new ApiErrorResponse("invalid_username", "用户名不能为空。"));
        }

        var plainPassword = string.IsNullOrEmpty(req.Password) ? null : req.Password;
        if (plainPassword is not null)
        {
            var pwdError = passwordService.ValidateNewPassword(plainPassword);
            if (pwdError is not null)
            {
                return BadRequest(new ApiErrorResponse("weak_password", pwdError));
            }
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new ApiErrorResponse("username_taken", $"用户名 '{username}' 已存在。"));
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return Conflict(new ApiErrorResponse("email_taken", $"邮箱 '{email}' 已存在。"));
        }

        var principal = await userProvisioningService.CreateHumanUserAsync(
            username,
            string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim(),
            email,
            plainPassword,
            req.IsInstanceAdmin,
            ct);

        return Created($"/api/admin/users/{principal.Id}", new AdminCreatedUserResponse(
            principal.Id,
            principal.UserProfile!.Username,
            principal.DisplayName,
            principal.UserProfile.Email,
            principal.UserProfile.Kind,
            principal.UserProfile.IsInstanceAdmin,
            principal.UserProfile.IsDisabled,
            !string.IsNullOrWhiteSpace(principal.UserProfile.PasswordHash)));
    }

    [HttpPatch("users/{principalId:guid}")]
    [EndpointName("updateAdminUser")]
    [ProducesResponseType<AdminUpdatedUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminUpdatedUserResponse>> UpdateUser(
        Guid principalId,
        [FromBody] AdminUpdateUserRequest req,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        var user = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.PrincipalId == principalId, ct);

        if (user?.Principal is null)
        {
            return NotFound(new ApiErrorResponse("user_not_found", "未找到目标用户。"));
        }

        var nextIsAdmin = req.IsInstanceAdmin ?? user.IsInstanceAdmin;
        var nextIsDisabled = req.IsDisabled ?? user.IsDisabled;

        var wasActiveAdmin = user.IsInstanceAdmin && !user.IsDisabled;
        var willBeActiveAdmin = nextIsAdmin && !nextIsDisabled;

        if (wasActiveAdmin && !willBeActiveAdmin)
        {
            // 锁定所有活跃超管行，防止并发降级/停用导致实例失去全部超管
            var otherActiveAdmins = await db.Users
                .FromSqlInterpolated(
                    $"SELECT * FROM issues.users WHERE is_instance_admin = true AND is_disabled = false FOR UPDATE")
                .Where(u => u.PrincipalId != principalId)
                .CountAsync(ct);

            if (otherActiveAdmins == 0)
            {
                await tx.RollbackAsync(ct);
                return Conflict(new ApiErrorResponse(
                    "last_instance_admin_protected",
                    "不能停用或降级最后一位活跃超管。"));
            }
        }

        if (!string.IsNullOrWhiteSpace(req.DisplayName))
        {
            user.Principal.DisplayName = req.DisplayName.Trim();
        }

        var becomingDisabled = !user.IsDisabled && nextIsDisabled;
        user.IsInstanceAdmin = nextIsAdmin;
        user.IsDisabled = nextIsDisabled;
        user.UpdatedAt = timeProvider.GetUtcNow();

        await db.SaveChangesAsync(ct);

        if (becomingDisabled)
        {
            await refreshTokenService.RevokeAllForPrincipalAsync(principalId, "user_disabled", ct);
        }

        await tx.CommitAsync(ct);

        return Ok(new AdminUpdatedUserResponse(
            user.PrincipalId,
            user.Username,
            user.Principal.DisplayName,
            user.Email,
            user.Kind,
            user.IsInstanceAdmin,
            user.IsDisabled,
            !string.IsNullOrWhiteSpace(user.PasswordHash),
            user.UpdatedAt));
    }

    [HttpGet("invites")]
    [EndpointName("listAdminInvites")]
    [ProducesResponseType<IReadOnlyList<AdminInviteItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<AdminInviteItemResponse>>> ListInvites(CancellationToken ct)
    {
        var items = await db.InviteCodes
            .AsNoTracking()
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new AdminInviteItemResponse(
                i.Id,
                i.CodePrefix,
                i.Note,
                i.MaxUses,
                i.UsedCount,
                i.ExpiresAt,
                i.RevokedAt,
                i.CreatedAt))
            .ToListAsync(ct);

        return Ok(items);
    }

    [HttpPost("invites")]
    [EndpointName("createAdminInvite")]
    [ProducesResponseType<AdminCreatedInviteResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AdminCreatedInviteResponse>> CreateInvite([FromBody] CreateInviteRequest req, CancellationToken ct)
    {
        if (req.MaxUses < 1 || req.MaxUses > 1000)
        {
            return BadRequest(new ApiErrorResponse("invalid_max_uses", "最大使用次数必须在 1 到 1000 之间。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var now = timeProvider.GetUtcNow();
        var plainCode = $"inv_{RefreshTokenService.GenerateOpaqueToken()[..24]}";

        var invite = new InviteCode
        {
            Id = Guid.CreateVersion7(),
            CodeHash = RefreshTokenService.HashOpaqueToken(plainCode),
            CodePrefix = plainCode[..10],
            Note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim(),
            MaxUses = req.MaxUses,
            UsedCount = 0,
            ExpiresAt = req.ExpiresInDays.HasValue && req.ExpiresInDays.Value > 0
                ? now.AddDays(req.ExpiresInDays.Value)
                : null,
            CreatedByPrincipalId = current.PrincipalId,
            CreatedAt = now
        };

        db.InviteCodes.Add(invite);
        await db.SaveChangesAsync(ct);

        return Created($"/api/admin/invites/{invite.Id}", new AdminCreatedInviteResponse(
            invite.Id,
            invite.CodePrefix,
            invite.Note,
            invite.MaxUses,
            invite.UsedCount,
            invite.ExpiresAt,
            invite.RevokedAt,
            invite.CreatedAt,
            plainCode));
    }

    [HttpDelete("invites/{id:guid}")]
    [EndpointName("revokeAdminInvite")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeInvite(Guid id, CancellationToken ct)
    {
        var invite = await db.InviteCodes.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invite is null)
        {
            return NotFound(new ApiErrorResponse("invite_not_found", "未找到该邀请码。"));
        }

        if (!invite.RevokedAt.HasValue)
        {
            invite.RevokedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }
}
