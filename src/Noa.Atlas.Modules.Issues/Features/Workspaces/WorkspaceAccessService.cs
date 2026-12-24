using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

public sealed class WorkspaceAccessService(IssuesDbContext db)
{
    public async Task<HashSet<Guid>> ExpandPrincipalGroupIdsAsync(Guid principalId, CancellationToken ct = default)
    {
        var members = await db.GroupMembers
            .AsNoTracking()
            .Select(gm => new { gm.GroupId, gm.MemberId })
            .ToListAsync(ct);

        var result = new HashSet<Guid> { principalId };
        var queue = new Queue<Guid>();
        queue.Enqueue(principalId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var gm in members)
            {
                if (gm.MemberId == current && result.Add(gm.GroupId))
                {
                    queue.Enqueue(gm.GroupId);
                }
            }
        }

        return result;
    }

    public async Task<Dictionary<Guid, WorkspaceRole>> GetAccessibleWorkspaceRolesAsync(
        Guid principalId,
        CancellationToken ct = default)
    {
        var principalIds = await ExpandPrincipalGroupIdsAsync(principalId, ct);

        var memberships = await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => principalIds.Contains(m.PrincipalId))
            .Select(m => new { m.WorkspaceId, m.Role })
            .ToListAsync(ct);

        return memberships
            .GroupBy(m => m.WorkspaceId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));
    }

    public async Task<WorkspaceRole?> GetMemberRoleAsync(
        Guid principalId,
        Guid workspaceId,
        CancellationToken ct = default)
    {
        var principalIds = await ExpandPrincipalGroupIdsAsync(principalId, ct);

        var roles = await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && principalIds.Contains(m.PrincipalId))
            .Select(m => m.Role)
            .ToListAsync(ct);

        return roles.Count == 0 ? null : roles.Max();
    }

    public async Task<HashSet<Guid>> GetAccessibleWorkspaceIdsAsync(
        Guid principalId,
        CancellationToken ct = default)
    {
        var roles = await GetAccessibleWorkspaceRolesAsync(principalId, ct);
        return roles.Keys.ToHashSet();
    }

    public async Task<bool> HasWorkspaceAccessAsync(
        Guid principalId,
        Guid workspaceId,
        WorkspaceRole minRole = WorkspaceRole.Guest,
        CancellationToken ct = default)
    {
        var role = await GetMemberRoleAsync(principalId, workspaceId, ct);
        return role.HasValue && role.Value >= minRole;
    }
}
