using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class ProjectAccessService(
    IssuesDbContext db,
    WorkspaceAccessService workspaceAccess)
{
    public Task<HashSet<Guid>> GetAccessibleProjectIdsAsync(
        Guid principalId,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default) =>
        GetAccessibleProjectIdsAsync(principalId, minRole, workspaceId: null, ct);

    public async Task<HashSet<Guid>> GetAccessibleProjectIdsAsync(
        Guid principalId,
        AclRole minRole,
        Guid? workspaceId,
        CancellationToken ct = default)
    {
        var principalIds = await workspaceAccess.ExpandPrincipalGroupIdsAsync(principalId, ct);
        var wsRoles = await workspaceAccess.GetAccessibleWorkspaceRolesAsync(principalId, ct);

        if (wsRoles.Count == 0)
        {
            return [];
        }

        if (workspaceId.HasValue && !wsRoles.ContainsKey(workspaceId.Value))
        {
            return [];
        }

        var projectsQuery = db.Projects.AsNoTracking();
        if (workspaceId.HasValue)
        {
            projectsQuery = projectsQuery.Where(p => p.WorkspaceId == workspaceId.Value);
        }
        else
        {
            var accessibleWsIds = wsRoles.Keys.ToList();
            projectsQuery = projectsQuery.Where(p => accessibleWsIds.Contains(p.WorkspaceId));
        }

        var projects = await projectsQuery
            .Select(p => new
            {
                p.Id,
                p.WorkspaceId,
                p.OwnerPrincipalId,
                p.Visibility,
                PathStr = p.Path.ToString()
            })
            .ToListAsync(ct);

        if (projects.Count == 0)
        {
            return [];
        }

        var projectMap = projects.ToDictionary(p => p.Id);
        var projectIds = projectMap.Keys.ToList();

        var acls = await db.AclEntries
            .AsNoTracking()
            .Where(a => a.ResourceType == "Project" &&
                        principalIds.Contains(a.PrincipalId) &&
                        projectIds.Contains(a.ResourceId))
            .Select(a => new { a.ResourceId, a.Role })
            .ToListAsync(ct);

        var aclByProject = acls
            .GroupBy(a => a.ResourceId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.Role));

        var directGrantPaths = new List<(Guid WorkspaceId, string Path, AclRole Role)>();
        foreach (var entry in aclByProject)
        {
            if (projectMap.TryGetValue(entry.Key, out var proj))
            {
                directGrantPaths.Add((proj.WorkspaceId, proj.PathStr, entry.Value));
            }
        }

        var accessible = new HashSet<Guid>();
        foreach (var p in projects)
        {
            // 铁律 1：非目标 Workspace 成员一律无权
            if (!wsRoles.TryGetValue(p.WorkspaceId, out var wsRole))
            {
                continue;
            }

            AclRole? ownerRole = p.OwnerPrincipalId == principalId ? AclRole.Admin : null;

            // 铁律 2：Private 项目仅 Owner 拥有 Admin 权限，同 Workspace 其他成员（含 Owner/Admin）绝对无权
            if (p.Visibility == ProjectVisibility.Private)
            {
                if (ownerRole.HasValue && ownerRole.Value >= minRole)
                {
                    accessible.Add(p.Id);
                }
                continue;
            }

            // 铁律 3 & 4：Shared 无默认基线；Workspace 按 WorkspaceRole 推导默认基线（Guest 无默认权限）
            AclRole? baseRole = p.Visibility == ProjectVisibility.Workspace
                ? wsRole switch
                {
                    WorkspaceRole.Owner or WorkspaceRole.Admin => AclRole.Admin,
                    WorkspaceRole.Member => AclRole.Member,
                    _ => null
                }
                : null;

            // 显式 Project ACL 及 ltree 祖先继承
            AclRole? aclRole = null;
            if (aclByProject.TryGetValue(p.Id, out var directRole))
            {
                aclRole = directRole;
            }

            foreach (var grant in directGrantPaths)
            {
                if (grant.WorkspaceId == p.WorkspaceId &&
                    (p.PathStr == grant.Path || p.PathStr.StartsWith(grant.Path + ".", StringComparison.Ordinal)))
                {
                    aclRole = MaxRole(aclRole, grant.Role);
                }
            }

            // 铁律 5：effectiveRole = Max(ownerRole, baseRole, aclRole)
            var effectiveRole = MaxRole(MaxRole(ownerRole, baseRole), aclRole);
            if (effectiveRole.HasValue && effectiveRole.Value >= minRole)
            {
                accessible.Add(p.Id);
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
        var projectWorkspaceId = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.WorkspaceId)
            .FirstOrDefaultAsync(ct);

        if (!projectWorkspaceId.HasValue)
        {
            return false;
        }

        var ids = await GetAccessibleProjectIdsAsync(principalId, minRole, projectWorkspaceId.Value, ct);
        return ids.Contains(projectId);
    }

    public async Task<bool> HasTaskAccessAsync(
        Guid principalId,
        TaskItem task,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default)
    {
        if (await HasProjectAccessAsync(principalId, task.ProjectId, minRole, ct))
        {
            return true;
        }

        var mountedProjectIds = await db.ProjectTasks
            .AsNoTracking()
            .Where(pt => pt.TaskId == task.Id)
            .Select(pt => pt.ProjectId)
            .ToListAsync(ct);

        if (mountedProjectIds.Count == 0)
        {
            return false;
        }

        var accessible = await GetAccessibleProjectIdsAsync(principalId, minRole, workspaceId: null, ct);
        return mountedProjectIds.Any(accessible.Contains);
    }

    private static AclRole? MaxRole(AclRole? left, AclRole? right)
    {
        if (!left.HasValue) return right;
        if (!right.HasValue) return left;
        return left.Value >= right.Value ? left.Value : right.Value;
    }
}
