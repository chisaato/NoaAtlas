using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Labels;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class UserProvisioningService(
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
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        var normalizedUsername = NormalizeUsername(username);
        var normalizedEmail = NormalizeEmail(email);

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
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedUsername : displayName.Trim(),
            CreatedAt = now,
            UserProfile = profile
        };
        profile.PrincipalId = principal.Id;

        db.Principals.Add(principal);

        var settings = await db.InstanceSettings
            .FirstOrDefaultAsync(s => s.Id == 1, ct);
        var onboardingMode = settings?.WorkspaceOnboardingMode ?? WorkspaceOnboardingMode.SharedDefaultWorkspace;

        Workspace targetWorkspace;
        WorkspaceRole role;
        if (!isInstanceAdmin && onboardingMode == WorkspaceOnboardingMode.PersonalWorkspacePerUser)
        {
            targetWorkspace = new Workspace
            {
                Id = Guid.CreateVersion7(),
                Name = "Default Workspace",
                Description = "个人默认工作空间",
                OwnerPrincipalId = principal.Id,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Workspaces.Add(targetWorkspace);
            await TaskLabelsService.EnsureDefaultWorkspaceLabelsAsync(db, targetWorkspace.Id, now, ct);
            role = WorkspaceRole.Owner;
        }
        else
        {
            targetWorkspace = await EnsureSharedDefaultWorkspaceAsync(principal.Id, now, ct);
            role = isInstanceAdmin || targetWorkspace.OwnerPrincipalId == principal.Id
                ? WorkspaceRole.Owner
                : await ResolveDefaultWorkspaceRoleAsync(ct);
        }

        var hasDefault = await db.WorkspaceMembers
            .AnyAsync(m => m.PrincipalId == principal.Id && m.IsDefault, ct);
        var hasMembership = await db.WorkspaceMembers
            .AnyAsync(m => m.WorkspaceId == targetWorkspace.Id && m.PrincipalId == principal.Id, ct);
        if (!hasMembership)
        {
            db.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = targetWorkspace.Id,
                PrincipalId = principal.Id,
                Role = role,
                IsDefault = !hasDefault,
                JoinedAt = now
            });
        }

        await EnsureDefaultScratchpadAsync(principal.Id, targetWorkspace.Id, now, ct);
        await db.SaveChangesAsync(ct);

        return principal;
    }

    public async Task<Workspace> EnsureSharedDefaultWorkspaceAsync(
        Guid fallbackOwnerPrincipalId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var settings = await db.InstanceSettings
            .FirstOrDefaultAsync(s => s.Id == 1, ct);

        Workspace? workspace = null;
        if (settings?.DefaultSharedWorkspaceId is Guid configuredId)
        {
            workspace = await db.Workspaces.FirstOrDefaultAsync(w => w.Id == configuredId, ct);
        }

        workspace ??= await db.Workspaces
            .OrderBy(w => w.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (workspace is null)
        {
            workspace = new Workspace
            {
                Id = Guid.CreateVersion7(),
                Name = "Default Workspace",
                Description = "默认工作空间",
                OwnerPrincipalId = fallbackOwnerPrincipalId,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Workspaces.Add(workspace);
            await TaskLabelsService.EnsureDefaultWorkspaceLabelsAsync(db, workspace.Id, now, ct);
        }

        if (settings is not null && settings.DefaultSharedWorkspaceId is null)
        {
            settings.DefaultSharedWorkspaceId = workspace.Id;
            settings.UpdatedAt = now;
        }

        return workspace;
    }

    public async Task EnsureDefaultScratchpadAsync(
        Guid ownerPrincipalId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var defaultWorkspace = await EnsureSharedDefaultWorkspaceAsync(ownerPrincipalId, now, ct);
        await EnsureDefaultScratchpadAsync(ownerPrincipalId, defaultWorkspace.Id, now, ct);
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

    private async Task<WorkspaceRole> ResolveDefaultWorkspaceRoleAsync(CancellationToken ct)
    {
        var defaultRoleRaw = await db.InstanceSettings
            .AsNoTracking()
            .Where(s => s.Id == 1)
            .Select(s => s.DefaultRole)
            .FirstOrDefaultAsync(ct);

        if (!string.IsNullOrWhiteSpace(defaultRoleRaw) &&
            Enum.TryParse<WorkspaceRole>(defaultRoleRaw.Trim(), ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        return WorkspaceRole.Member;
    }

    public static string NormalizeUsername(string username) => username.Trim().ToLowerInvariant();

    public static string? NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        return email.Trim().ToLowerInvariant();
    }
}
