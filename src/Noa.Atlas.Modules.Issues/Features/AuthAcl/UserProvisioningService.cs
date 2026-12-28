using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Labels;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed partial class UserProvisioningService(
    IssuesDbContext db,
    PasswordService passwordService,
    TimeProvider timeProvider)
{
    public async Task<Principal> CreateHumanUserAsync(
        string username,
        string displayName,
        string? email,
        string? plainPassword,
        bool isInstanceAdmin = false,
        string? workspaceNameOverride = null,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        var normalizedUsername = NormalizeUsername(username);
        var normalizedEmail = NormalizeEmail(email);
        var effectiveDisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedUsername : displayName.Trim();

        var profile = new UserProfile
        {
            Username = normalizedUsername,
            Email = normalizedEmail,
            Kind = PrincipalKind.Human,
            IsInstanceAdmin = isInstanceAdmin,
            IsDisabled = false,
            UpdatedAt = now
        };

        if (!string.IsNullOrWhiteSpace(plainPassword))
        {
            profile.PasswordHash = passwordService.Hash(profile, plainPassword);
        }

        var principal = new Principal
        {
            Id = Guid.CreateVersion7(),
            Type = PrincipalType.User,
            DisplayName = effectiveDisplayName,
            CreatedAt = now,
            UserProfile = profile
        };
        profile.PrincipalId = principal.Id;

        db.Principals.Add(principal);

        // 任何新人类用户一律拥有专属独立个人工作区，绝不自动加入其他人的共享工作区
        await CreatePersonalWorkspaceForUserAsync(
            principal.Id,
            effectiveDisplayName,
            workspaceNameOverride,
            now,
            ct);

        await db.SaveChangesAsync(ct);
        return principal;
    }

    public async Task<Workspace> CreatePersonalWorkspaceForUserAsync(
        Guid principalId,
        string displayName,
        string? workspaceNameOverride,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var wsName = !string.IsNullOrWhiteSpace(workspaceNameOverride)
            ? workspaceNameOverride.Trim()
            : BuildDefaultPersonalWorkspaceName(displayName);

        var workspace = new Workspace
        {
            Id = Guid.CreateVersion7(),
            Name = wsName,
            Description = "个人默认工作空间",
            OwnerPrincipalId = principalId,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Workspaces.Add(workspace);

        await TaskLabelsService.EnsureDefaultWorkspaceLabelsAsync(db, workspace.Id, now, ct);

        var hasDefault = await db.WorkspaceMembers
            .AnyAsync(m => m.PrincipalId == principalId && m.IsDefault, ct);

        db.WorkspaceMembers.Add(new WorkspaceMember
        {
            WorkspaceId = workspace.Id,
            PrincipalId = principalId,
            Role = WorkspaceRole.Owner,
            IsDefault = !hasDefault,
            JoinedAt = now
        });

        await EnsureDefaultScratchpadAsync(principalId, workspace.Id, now, ct);
        return workspace;
    }

    public async Task EnsureDefaultScratchpadAsync(
        Guid ownerPrincipalId,
        Guid workspaceId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var hasScratchpad = await db.Projects
            .AnyAsync(p => p.WorkspaceId == workspaceId && p.OwnerPrincipalId == ownerPrincipalId && p.IsImplicit, ct);
        if (hasScratchpad)
        {
            return;
        }

        var todoWorkflow = await db.Workflows
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.WorkspaceId == null && w.Key == "todo", ct);

        var projectId = Guid.CreateVersion7();
        db.Projects.Add(new Project
        {
            Id = projectId,
            WorkspaceId = workspaceId,
            Path = new LTree(Project.ToLTreeLabel(projectId)),
            Name = "速记本",
            Description = "个人默认私有速记本：无前缀，使用全局 #数字编号与极简二态。",
            KeyPrefix = null,
            WorkflowId = todoWorkflow?.Id,
            IsImplicit = true,
            Visibility = ProjectVisibility.Private,
            OwnerPrincipalId = ownerPrincipalId,
            CreatedAt = now
        });
    }

    public static string BuildDefaultPersonalWorkspaceName(string displayName)
    {
        var baseName = string.IsNullOrWhiteSpace(displayName) ? "个人" : displayName.Trim();
        var candidate = $"{baseName} 的工作区";
        return candidate.Length <= 120 ? candidate : candidate[..120];
    }

    public static string NormalizeUsername(string username) => username.Trim().ToLowerInvariant();

    public static bool IsValidUsername(string normalizedUsername) =>
        !string.IsNullOrWhiteSpace(normalizedUsername) && UsernameRegex().IsMatch(normalizedUsername);

    public static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        return email.Trim().ToLowerInvariant();
    }

    public static bool IsValidEmail(string normalizedEmail) =>
        normalizedEmail.Length <= 254 && EmailRegex().IsMatch(normalizedEmail);

    public static bool TryMapUserUniqueViolation(DbUpdateException ex, out string code, out string message)
    {
        if (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            var constraint = (pg.ConstraintName ?? string.Empty).ToLowerInvariant();
            if (constraint.Contains("email"))
            {
                code = "email_already_exists";
                message = "该邮箱已被其他账号使用。";
                return true;
            }

            if (constraint.Contains("username"))
            {
                code = "username_already_exists";
                message = "该用户名已被其他账号使用。";
                return true;
            }
        }

        code = string.Empty;
        message = string.Empty;
        return false;
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]{1,31}$")]
    private static partial Regex UsernameRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();
}
