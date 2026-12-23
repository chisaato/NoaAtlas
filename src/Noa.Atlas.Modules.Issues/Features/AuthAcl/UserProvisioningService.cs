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
        await EnsureDefaultScratchpadAsync(principal.Id, now, ct);
        await db.SaveChangesAsync(ct);

        return principal;
    }

    public async Task EnsureDefaultScratchpadAsync(
        Guid ownerPrincipalId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var hasScratchpad = await db.Projects
            .AnyAsync(p => p.OwnerPrincipalId == ownerPrincipalId && p.IsImplicit, ct);
        if (hasScratchpad)
        {
            return;
        }

        var todoWorkflow = await db.Workflows
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Key == "todo", ct);

        var projectId = Guid.CreateVersion7();
        db.Projects.Add(new Project
        {
            Id = projectId,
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
