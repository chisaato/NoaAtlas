using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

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
        Dictionary<string, OidcProviderPolicy>? ProviderPolicies);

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

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
    {
        var snapshot = await settingsService.GetSnapshotAsync(ct);
        return Ok(BuildSettingsResponse(snapshot));
    }

    [HttpPatch("settings")]
    public async Task<IActionResult> UpdateSettings([FromBody] UpdateSettingsRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var updated = await settingsService.UpdateAsync(
            req.AllowLocalRegistration,
            req.AllowOidcCreateUser,
            req.DefaultRole,
            req.ProviderPolicies,
            current.PrincipalId,
            ct);

        return Ok(BuildSettingsResponse(updated));
    }

    private object BuildSettingsResponse(InstanceSettingsSnapshot snapshot)
    {
        // 仅返回只读静态连接摘要，绝对不暴露 ClientSecret
        var configuredProviders = authOptions.Value.Oidc.Providers
            .Where(p => !string.IsNullOrWhiteSpace(p.Key))
            .Select(p =>
            {
                var key = p.Key.Trim().ToLowerInvariant();
                snapshot.ProviderPolicies.TryGetValue(key, out var policy);
                return new
                {
                    key,
                    displayName = string.IsNullOrWhiteSpace(p.DisplayName) ? p.Key.Trim() : p.DisplayName.Trim(),
                    authority = p.Authority,
                    clientId = p.ClientId,
                    groupsClaim = p.GroupsClaim,
                    enabled = p.Enabled,
                    policy = policy ?? new OidcProviderPolicy(null, [], false)
                };
            })
            .ToArray();

        return new
        {
            allowLocalRegistration = snapshot.AllowLocalRegistration,
            allowOidcCreateUser = snapshot.AllowOidcCreateUser,
            defaultRole = snapshot.DefaultRole,
            providerPolicies = snapshot.ProviderPolicies,
            configuredProviders,
            updatedAt = snapshot.UpdatedAt,
            updatedByPrincipalId = snapshot.UpdatedByPrincipalId
        };
    }

    [HttpGet("users")]
    public async Task<IActionResult> ListUsers(CancellationToken ct)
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
                principalId = u.PrincipalId,
                username = u.Username,
                displayName = u.Principal != null ? u.Principal.DisplayName : u.Username,
                email = u.Email,
                kind = u.Kind,
                isInstanceAdmin = u.IsInstanceAdmin,
                isDisabled = u.IsDisabled,
                hasPassword = u.PasswordHash != null && u.PasswordHash != "",
                createdAt = u.Principal != null ? u.Principal.CreatedAt : u.UpdatedAt,
                updatedAt = u.UpdatedAt
            })
            .ToListAsync(ct);

        var items = users.Select(u => new
        {
            u.principalId,
            u.username,
            u.displayName,
            u.email,
            u.kind,
            u.isInstanceAdmin,
            u.isDisabled,
            u.hasPassword,
            externalIdentityCount = identityCounts.GetValueOrDefault(u.principalId),
            activeSessionCount = sessionCounts.GetValueOrDefault(u.principalId),
            u.createdAt,
            u.updatedAt
        });

        return Ok(items);
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] AdminCreateUserRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Username))
        {
            return BadRequest(new { code = "invalid_username", error = "用户名不能为空。" });
        }

        var plainPassword = string.IsNullOrEmpty(req.Password) ? null : req.Password;
        if (plainPassword is not null)
        {
            var pwdError = passwordService.ValidateNewPassword(plainPassword);
            if (pwdError is not null)
            {
                return BadRequest(new { code = "weak_password", error = pwdError });
            }
        }

        var username = UserProvisioningService.NormalizeUsername(req.Username);
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new { code = "username_taken", error = $"用户名 '{username}' 已存在。" });
        }

        var email = UserProvisioningService.NormalizeEmail(req.Email);
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct))
        {
            return Conflict(new { code = "email_taken", error = $"邮箱 '{email}' 已存在。" });
        }

        var principal = await userProvisioningService.CreateHumanUserAsync(
            username,
            string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim(),
            email,
            plainPassword,
            req.IsInstanceAdmin,
            ct);

        return Created($"/api/admin/users/{principal.Id}", new
        {
            principalId = principal.Id,
            username = principal.UserProfile!.Username,
            displayName = principal.DisplayName,
            email = principal.UserProfile.Email,
            kind = principal.UserProfile.Kind,
            isInstanceAdmin = principal.UserProfile.IsInstanceAdmin,
            isDisabled = principal.UserProfile.IsDisabled,
            hasPassword = !string.IsNullOrWhiteSpace(principal.UserProfile.PasswordHash)
        });
    }

    [HttpPatch("users/{principalId:guid}")]
    public async Task<IActionResult> UpdateUser(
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
            return NotFound(new { code = "user_not_found", error = "未找到目标用户。" });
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
                return Conflict(new
                {
                    code = "last_instance_admin_protected",
                    error = "不能停用或降级最后一位活跃超管。"
                });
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

        return Ok(new
        {
            principalId = user.PrincipalId,
            username = user.Username,
            displayName = user.Principal.DisplayName,
            email = user.Email,
            kind = user.Kind,
            isInstanceAdmin = user.IsInstanceAdmin,
            isDisabled = user.IsDisabled,
            hasPassword = !string.IsNullOrWhiteSpace(user.PasswordHash),
            updatedAt = user.UpdatedAt
        });
    }

    [HttpGet("invites")]
    public async Task<IActionResult> ListInvites(CancellationToken ct)
    {
        var items = await db.InviteCodes
            .AsNoTracking()
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new
            {
                id = i.Id,
                codePrefix = i.CodePrefix,
                note = i.Note,
                maxUses = i.MaxUses,
                usedCount = i.UsedCount,
                expiresAt = i.ExpiresAt,
                revokedAt = i.RevokedAt,
                createdAt = i.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(items);
    }

    [HttpPost("invites")]
    public async Task<IActionResult> CreateInvite([FromBody] CreateInviteRequest req, CancellationToken ct)
    {
        if (req.MaxUses < 1 || req.MaxUses > 1000)
        {
            return BadRequest(new { code = "invalid_max_uses", error = "最大使用次数必须在 1 到 1000 之间。" });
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

        return Created($"/api/admin/invites/{invite.Id}", new
        {
            id = invite.Id,
            codePrefix = invite.CodePrefix,
            note = invite.Note,
            maxUses = invite.MaxUses,
            usedCount = invite.UsedCount,
            expiresAt = invite.ExpiresAt,
            revokedAt = invite.RevokedAt,
            createdAt = invite.CreatedAt,
            plainTextCode = plainCode
        });
    }

    [HttpDelete("invites/{id:guid}")]
    public async Task<IActionResult> RevokeInvite(Guid id, CancellationToken ct)
    {
        var invite = await db.InviteCodes.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invite is null)
        {
            return NotFound(new { code = "invite_not_found", error = "未找到该邀请码。" });
        }

        if (!invite.RevokedAt.HasValue)
        {
            invite.RevokedAt = timeProvider.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }
}
