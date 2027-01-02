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

    public async Task<HashSet<Guid>> GetSharedCollaboratorIdsAsync(
        Guid guestPrincipalId,
        Guid workspaceId,
        CancellationToken ct = default)
    {
        var result = new HashSet<Guid> { guestPrincipalId };
        var guestProjectIds = await GetAccessibleProjectIdsAsync(
            guestPrincipalId, AclRole.Viewer, workspaceId, ct);
        if (guestProjectIds.Count == 0)
        {
            return result;
        }

        var wsMembers = await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId)
            .Select(m => new { m.PrincipalId, m.Role })
            .ToListAsync(ct);

        var wsProjects = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId)
            .Select(p => new
            {
                p.Id,
                p.OwnerPrincipalId,
                p.Visibility,
                PathStr = p.Path.ToString()
            })
            .ToListAsync(ct);

        var guestProjects = wsProjects.Where(p => guestProjectIds.Contains(p.Id)).ToList();
        if (guestProjects.Count == 0)
        {
            return result;
        }

        var wsProjectIds = wsProjects.Select(p => p.Id).ToList();
        var projectPathById = wsProjects.ToDictionary(p => p.Id, p => p.PathStr);

        var acls = await db.AclEntries
            .AsNoTracking()
            .Where(a => a.ResourceType == "Project" && wsProjectIds.Contains(a.ResourceId))
            .Select(a => new { a.PrincipalId, a.ResourceId })
            .ToListAsync(ct);

        var directGrantPathsByPrincipal = acls
            .Where(a => projectPathById.ContainsKey(a.ResourceId))
            .GroupBy(a => a.PrincipalId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => projectPathById[x.ResourceId]).ToList());

        var memberIds = wsMembers.Select(m => m.PrincipalId).ToHashSet();
        var groupMap = (await db.GroupMembers
                .AsNoTracking()
                .Where(g => memberIds.Contains(g.MemberId))
                .Select(g => new { g.MemberId, g.GroupId })
                .ToListAsync(ct))
            .GroupBy(g => g.MemberId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.GroupId).ToHashSet());

        foreach (var member in wsMembers)
        {
            if (member.PrincipalId == guestPrincipalId)
            {
                continue;
            }

            groupMap.TryGetValue(member.PrincipalId, out var memberGroups);

            var sharesAnyProject = guestProjects.Any(gp =>
            {
                if (gp.OwnerPrincipalId == member.PrincipalId)
                {
                    return true;
                }
                if (gp.Visibility == ProjectVisibility.Private)
                {
                    return false;
                }
                if (gp.Visibility == ProjectVisibility.Workspace && member.Role >= WorkspaceRole.Member)
                {
                    return true;
                }

                if (directGrantPathsByPrincipal.TryGetValue(member.PrincipalId, out var selfPaths) &&
                    selfPaths.Any(path => gp.PathStr == path || gp.PathStr.StartsWith(path + ".", StringComparison.Ordinal)))
                {
                    return true;
                }

                if (memberGroups is not null)
                {
                    foreach (var gid in memberGroups)
                    {
                        if (directGrantPathsByPrincipal.TryGetValue(gid, out var groupPaths) &&
                            groupPaths.Any(path => gp.PathStr == path || gp.PathStr.StartsWith(path + ".", StringComparison.Ordinal)))
                        {
                            return true;
                        }
                    }
                }

                return false;
            });

            if (sharesAnyProject)
            {
                result.Add(member.PrincipalId);
            }
        }

        return result;
    }

    private static AclRole? MaxRole(AclRole? left, AclRole? right)
    {
        if (!left.HasValue) return right;
        if (!right.HasValue) return left;
        return left.Value >= right.Value ? left.Value : right.Value;
    }
}
