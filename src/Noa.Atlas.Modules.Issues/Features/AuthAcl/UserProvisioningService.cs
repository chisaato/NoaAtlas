using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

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

        var defaultWorkspace = await EnsureDefaultWorkspaceAsync(principal.Id, now, ct);

        var role = isInstanceAdmin || defaultWorkspace.OwnerPrincipalId == principal.Id
            ? WorkspaceRole.Owner
            : await ResolveDefaultWorkspaceRoleAsync(ct);

        var hasMembership = await db.WorkspaceMembers
            .AnyAsync(m => m.WorkspaceId == defaultWorkspace.Id && m.PrincipalId == principal.Id, ct);
        if (!hasMembership)
        {
            db.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = defaultWorkspace.Id,
                PrincipalId = principal.Id,
                Role = role,
                JoinedAt = now
            });
        }

        await EnsureDefaultScratchpadAsync(principal.Id, defaultWorkspace.Id, now, ct);
        await db.SaveChangesAsync(ct);

        return principal;
    }

    public async Task<Workspace> EnsureDefaultWorkspaceAsync(
        Guid fallbackOwnerPrincipalId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var workspace = await db.Workspaces
            .FirstOrDefaultAsync(w => w.IsDefault, ct)
            ?? await db.Workspaces.FirstOrDefaultAsync(w => w.Slug == "default", ct);

        if (workspace is not null)
        {
            if (!workspace.IsDefault)
            {
                workspace.IsDefault = true;
                workspace.UpdatedAt = now;
            }
            return workspace;
        }

        workspace = new Workspace
        {
            Id = Guid.CreateVersion7(),
            Slug = "default",
            Name = "Default Workspace",
            Description = "默认工作空间",
            IsDefault = true,
            OwnerPrincipalId = fallbackOwnerPrincipalId,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Workspaces.Add(workspace);
        return workspace;
    }

    public async Task EnsureDefaultScratchpadAsync(
        Guid ownerPrincipalId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var defaultWorkspace = await EnsureDefaultWorkspaceAsync(ownerPrincipalId, now, ct);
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
