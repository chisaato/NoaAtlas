using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class ProjectAccessService(IssuesDbContext db)
{
    public async Task<HashSet<Guid>> GetAccessibleProjectIdsAsync(
        Guid principalId,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default)
    {
        var principalIds = await ExpandPrincipalGroupIdsAsync(principalId, ct);

        var projects = await db.Projects
            .AsNoTracking()
            .Select(p => new
            {
                p.Id,
                p.OwnerPrincipalId,
                p.Visibility,
                PathStr = p.Path.ToString()
            })
            .ToListAsync(ct);

        var acls = await db.AclEntries
            .AsNoTracking()
            .Where(a => a.ResourceType == "Project" && principalIds.Contains(a.PrincipalId))
            .Select(a => new { a.ResourceId, a.Role })
            .ToListAsync(ct);

        var projectMap = projects.ToDictionary(p => p.Id);
        var aclByProject = acls
            .GroupBy(a => a.ResourceId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));

        var directGrantPaths = new List<(string Path, AclRole Role)>();
        foreach (var entry in aclByProject)
        {
            if (projectMap.TryGetValue(entry.Key, out var proj))
            {
                directGrantPaths.Add((proj.PathStr, entry.Value));
            }
        }

        var accessible = new HashSet<Guid>();
        foreach (var p in projects)
        {
            if (p.OwnerPrincipalId == principalId)
            {
                accessible.Add(p.Id);
                continue;
            }

            if (p.Visibility == ProjectVisibility.Workspace && minRole <= AclRole.Member)
            {
                accessible.Add(p.Id);
                continue;
            }

            if (aclByProject.TryGetValue(p.Id, out var directRole) && directRole >= minRole)
            {
                accessible.Add(p.Id);
                continue;
            }

            // 沿 ltree 向上检查祖先项目是否已对当前主体或所在组授权
            foreach (var grant in directGrantPaths)
            {
                if (grant.Role >= minRole &&
                    (p.PathStr == grant.Path || p.PathStr.StartsWith(grant.Path + ".", StringComparison.Ordinal)))
                {
                    accessible.Add(p.Id);
                    break;
                }
            }
        }

        return accessible;
    }

    public async Task<bool> HasProjectAccessAsync(
        Guid principalId,
        Guid projectId,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default)
    {
        var ids = await GetAccessibleProjectIdsAsync(principalId, minRole, ct);
        return ids.Contains(projectId);
    }

    public async Task<bool> HasTaskAccessAsync(
        Guid principalId,
        TaskItem task,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default)
    {
        var accessible = await GetAccessibleProjectIdsAsync(principalId, minRole, ct);
        if (accessible.Contains(task.ProjectId))
        {
            return true;
        }

        var mountedProjectIds = await db.ProjectTasks
            .AsNoTracking()
            .Where(pt => pt.TaskId == task.Id)
            .Select(pt => pt.ProjectId)
            .ToListAsync(ct);

        return mountedProjectIds.Any(accessible.Contains);
    }

    private async Task<HashSet<Guid>> ExpandPrincipalGroupIdsAsync(Guid principalId, CancellationToken ct)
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
}
