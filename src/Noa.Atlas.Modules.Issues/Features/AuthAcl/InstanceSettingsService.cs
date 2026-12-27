using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed record OidcProviderPolicy(
    bool? AllowCreateUserOverride,
    string[] AllowedGroups,
    bool RequireInvite);

public sealed record EffectiveOidcProviderPolicy(
    bool CanCreateUser,
    string? BlockedReason,
    string[] AllowedGroups,
    bool RequireInvite);

public sealed record InstanceSettingsSnapshot(
    bool AllowLocalRegistration,
    bool AllowOidcCreateUser,
    string DefaultRole,
    WorkspaceOnboardingMode WorkspaceOnboardingMode,
    Guid? DefaultSharedWorkspaceId,
    Dictionary<string, OidcProviderPolicy> ProviderPolicies,
    DateTimeOffset UpdatedAt,
    Guid? UpdatedByPrincipalId);

public sealed record InviteCodeConsumeResult(
    bool Succeeded,
    string? ErrorMessage = null);

public sealed class InstanceSettingsService(
    IssuesDbContext db,
    TimeProvider timeProvider,
    ILogger<InstanceSettingsService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<InstanceSettings> EnsureSettingsRowAsync(CancellationToken ct = default)
    {
        var row = await db.InstanceSettings.FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (row is not null)
        {
            return row;
        }

        row = new InstanceSettings
        {
            Id = 1,
            AllowLocalRegistration = false,
            AllowOidcCreateUser = false,
            DefaultRole = "Member",
            WorkspaceOnboardingMode = WorkspaceOnboardingMode.SharedDefaultWorkspace,
            ProviderPoliciesJson = "{}",
            UpdatedAt = timeProvider.GetUtcNow()
        };
        db.InstanceSettings.Add(row);

        try
        {
            await db.SaveChangesAsync(ct);
            return row;
        }
        catch (DbUpdateException ex)
        {
            // 并发初始化时其他节点已写入单例行，重新读取即可
            logger.LogDebug(ex, "instance_settings 单例行已由并发启动创建，改为回读。");
            db.Entry(row).State = EntityState.Detached;
            return await db.InstanceSettings.FirstAsync(x => x.Id == 1, ct);
        }
    }

    public async Task<InstanceSettingsSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        var row = await db.InstanceSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? await EnsureSettingsRowAsync(ct);

        return ToSnapshot(row);
    }

    public async Task<InstanceSettingsSnapshot> UpdateAsync(
        bool? allowLocalRegistration,
        bool? allowOidcCreateUser,
        string? defaultRole,
        WorkspaceOnboardingMode? workspaceOnboardingMode,
        Guid? defaultSharedWorkspaceId,
        Dictionary<string, OidcProviderPolicy>? providerPolicies,
        Guid updatedByPrincipalId,
        CancellationToken ct = default)
    {
        await EnsureSettingsRowAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var row = await db.InstanceSettings
            .FromSqlInterpolated($"SELECT * FROM issues.instance_settings WHERE id = 1 FOR UPDATE")
            .FirstAsync(ct);

        if (allowLocalRegistration.HasValue)
        {
            row.AllowLocalRegistration = allowLocalRegistration.Value;
        }

        if (allowOidcCreateUser.HasValue)
        {
            row.AllowOidcCreateUser = allowOidcCreateUser.Value;
        }

        if (!string.IsNullOrWhiteSpace(defaultRole))
        {
            row.DefaultRole = defaultRole.Trim();
        }

        if (workspaceOnboardingMode.HasValue)
        {
            row.WorkspaceOnboardingMode = workspaceOnboardingMode.Value;
        }

        if (defaultSharedWorkspaceId.HasValue)
        {
            row.DefaultSharedWorkspaceId = defaultSharedWorkspaceId.Value;
        }

        if (providerPolicies is not null)
        {
            var normalized = new Dictionary<string, OidcProviderPolicy>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, policy) in providerPolicies)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    continue;
                }

                var groups = (policy.AllowedGroups ?? [])
                    .Where(g => !string.IsNullOrWhiteSpace(g))
                    .Select(g => g.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                normalized[key.Trim().ToLowerInvariant()] = new OidcProviderPolicy(
                    policy.AllowCreateUserOverride,
                    groups,
                    policy.RequireInvite);
            }

            row.ProviderPoliciesJson = JsonSerializer.Serialize(normalized, JsonOptions);
        }

        row.UpdatedAt = timeProvider.GetUtcNow();
        row.UpdatedByPrincipalId = updatedByPrincipalId;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToSnapshot(row);
    }

    public static EffectiveOidcProviderPolicy EvaluateOidcCreatePolicy(
        InstanceSettingsSnapshot snapshot,
        string providerKey,
        IReadOnlyList<string> userGroups)
    {
        snapshot.ProviderPolicies.TryGetValue(providerKey, out var perProvider);
        var allowed = perProvider?.AllowCreateUserOverride ?? snapshot.AllowOidcCreateUser;
        var allowedGroups = perProvider?.AllowedGroups ?? [];
        var requireInvite = perProvider?.RequireInvite ?? false;

        if (!allowed)
        {
            return new EffectiveOidcProviderPolicy(
                false,
                "当前实例未允许通过该 OIDC 提供方创建新账号。",
                allowedGroups,
                requireInvite);
        }

        if (allowedGroups.Length > 0)
        {
            var groupSet = new HashSet<string>(userGroups, StringComparer.OrdinalIgnoreCase);
            if (!allowedGroups.Any(groupSet.Contains))
            {
                return new EffectiveOidcProviderPolicy(
                    false,
                    "当前外部账号所属用户组不在允许建号范围内。",
                    allowedGroups,
                    requireInvite);
            }
        }

        return new EffectiveOidcProviderPolicy(true, null, allowedGroups, requireInvite);
    }

    public async Task<InviteCodeConsumeResult> TryConsumeInviteCodeAsync(string? rawCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawCode))
        {
            return new InviteCodeConsumeResult(false, "当前策略要求提供有效邀请码。");
        }

        var now = timeProvider.GetUtcNow();
        var hash = RefreshTokenService.HashOpaqueToken(rawCode);

        var invite = await db.InviteCodes
            .FromSqlInterpolated($"SELECT * FROM issues.invite_codes WHERE code_hash = {hash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (invite is null)
        {
            return new InviteCodeConsumeResult(false, "邀请码无效。");
        }

        if (invite.RevokedAt.HasValue)
        {
            return new InviteCodeConsumeResult(false, "邀请码已被吊销。");
        }

        if (invite.ExpiresAt.HasValue && now >= invite.ExpiresAt.Value)
        {
            return new InviteCodeConsumeResult(false, "邀请码已过期。");
        }

        if (invite.UsedCount >= invite.MaxUses)
        {
            return new InviteCodeConsumeResult(false, "邀请码使用次数已用尽。");
        }

        invite.UsedCount += 1;
        return new InviteCodeConsumeResult(true);
    }

    private static InstanceSettingsSnapshot ToSnapshot(InstanceSettings row)
    {
        Dictionary<string, OidcProviderPolicy> policies;
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, OidcProviderPolicy>>(
                string.IsNullOrWhiteSpace(row.ProviderPoliciesJson) ? "{}" : row.ProviderPoliciesJson,
                JsonOptions);
            policies = parsed is not null
                ? new Dictionary<string, OidcProviderPolicy>(parsed, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, OidcProviderPolicy>(StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            policies = new Dictionary<string, OidcProviderPolicy>(StringComparer.OrdinalIgnoreCase);
        }

        return new InstanceSettingsSnapshot(
            row.AllowLocalRegistration,
            row.AllowOidcCreateUser,
            row.DefaultRole,
            row.WorkspaceOnboardingMode,
            row.DefaultSharedWorkspaceId,
            policies,
            row.UpdatedAt,
            row.UpdatedByPrincipalId);
    }
}

public sealed class BootstrapAdminSeeder(
    IssuesDbContext db,
    IOptions<AuthOptions> options,
    InstanceSettingsService settingsService,
    UserProvisioningService userProvisioningService,
    PasswordService passwordService,
    TimeProvider timeProvider,
    ILogger<BootstrapAdminSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        await settingsService.EnsureSettingsRowAsync(ct);

        var bootstrap = options.Value.BootstrapAdmin;
        if (!bootstrap.Enabled || string.IsNullOrWhiteSpace(bootstrap.Username))
        {
            var hasHumanUser = await db.Users
                .AsNoTracking()
                .AnyAsync(u => u.Kind == PrincipalKind.Human, ct);
            if (!hasHumanUser)
            {
                var tokenHint = !string.IsNullOrWhiteSpace(options.Value.SetupToken)
                    ? "已启用 Auth:SetupToken 口令保护"
                    : "未启用 Auth:SetupToken 口令保护";
                logger.LogInformation("当前实例尚未初始化人类用户，请访问前端 /setup 完成开箱引导（{TokenHint}）。", tokenHint);
                return;
            }

            var hasActiveAdmin = await db.Users
                .AsNoTracking()
                .AnyAsync(u => u.IsInstanceAdmin && !u.IsDisabled, ct);
            if (!hasActiveAdmin)
            {
                logger.LogWarning("未配置 Auth:BootstrapAdmin，且数据库中不存在活跃的实例超级管理员账号，管理后台将无法登录。");
            }
            return;
        }

        var username = UserProvisioningService.NormalizeUsername(bootstrap.Username);
        var existing = await db.Users
            .Include(u => u.Principal)
            .FirstOrDefaultAsync(u => u.Username == username, ct);

        if (existing is not null)
        {
            var now = timeProvider.GetUtcNow();
            var changed = false;
            if (!existing.IsInstanceAdmin)
            {
                existing.IsInstanceAdmin = true;
                changed = true;
            }

            if (existing.IsDisabled)
            {
                existing.IsDisabled = false;
                changed = true;
            }

            // 仅在用户尚未设置密码时补写启动密码，避免重启覆盖用户已修改的密码
            if (string.IsNullOrWhiteSpace(existing.PasswordHash) && !string.IsNullOrWhiteSpace(bootstrap.Password))
            {
                existing.PasswordHash = passwordService.Hash(existing, bootstrap.Password);
                changed = true;
            }

            // 幂等确保默认共享 Workspace 存在且引导超管为 Owner
            var defaultWorkspace = await userProvisioningService.EnsureSharedDefaultWorkspaceAsync(existing.PrincipalId, now, ct);
            var existingMember = await db.WorkspaceMembers
                .FirstOrDefaultAsync(m => m.WorkspaceId == defaultWorkspace.Id && m.PrincipalId == existing.PrincipalId, ct);
            if (existingMember is null)
            {
                var hasDefault = await db.WorkspaceMembers
                    .AnyAsync(m => m.PrincipalId == existing.PrincipalId && m.IsDefault, ct);
                db.WorkspaceMembers.Add(new WorkspaceMember
                {
                    WorkspaceId = defaultWorkspace.Id,
                    PrincipalId = existing.PrincipalId,
                    Role = WorkspaceRole.Owner,
                    IsDefault = !hasDefault,
                    JoinedAt = now
                });
                changed = true;
            }
            else if (existingMember.Role != WorkspaceRole.Owner)
            {
                existingMember.Role = WorkspaceRole.Owner;
                changed = true;
            }

            if (changed)
            {
                existing.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                logger.LogInformation("已幂等同步启动超管账号：{Username}", username);
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(bootstrap.Password))
        {
            logger.LogWarning("Auth:BootstrapAdmin:Enabled 已开启，但未配置 Password，跳过新建超管 {Username}。", username);
            return;
        }

        var displayName = string.IsNullOrWhiteSpace(bootstrap.DisplayName) ? bootstrap.Username.Trim() : bootstrap.DisplayName.Trim();
        await userProvisioningService.CreateHumanUserAsync(
            username,
            displayName,
            bootstrap.Email,
            bootstrap.Password,
            isInstanceAdmin: true,
            ct);

        logger.LogInformation("已通过 BootstrapAdmin 创建初始超管账号：{Username}", username);
    }
}
