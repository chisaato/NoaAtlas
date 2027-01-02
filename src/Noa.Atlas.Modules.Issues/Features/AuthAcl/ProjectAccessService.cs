using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class ProjectAccessService(
    IssuesDbContext db,
    IPermissionEvaluator permissionEvaluator)
{
    public Task<HashSet<Guid>> GetAccessibleProjectIdsAsync(
        Guid principalId,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default) =>
        GetAccessibleProjectIdsAsync(principalId, minRole, workspaceId: null, ct);

    public Task<HashSet<Guid>> GetAccessibleProjectIdsAsync(
        Guid principalId,
        AclRole minRole,
        Guid? workspaceId,
        CancellationToken ct = default) =>
        permissionEvaluator.GetProjectsWithPermissionAsync(principalId, MapRoleToPermission(minRole), workspaceId, ct);

    public async Task<bool> HasProjectAccessAsync(
        Guid principalId,
        Guid projectId,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default)
    {
        var result = await permissionEvaluator.EvaluateProjectAsync(
            principalId,
            projectId,
            MapRoleToPermission(minRole),
            taskActor: null,
            ct);
        return result.Allowed;
    }

    public async Task<bool> HasTaskAccessAsync(
        Guid principalId,
        TaskItem task,
        AclRole minRole = AclRole.Viewer,
        CancellationToken ct = default)
    {
        var result = await permissionEvaluator.EvaluateTaskAsync(
            principalId,
            task,
            MapRoleToPermission(minRole),
            ct);
        return result.Allowed;
    }

    public static string MapRoleToPermission(AclRole minRole) => minRole switch
    {
        AclRole.Admin => AtlasPermissions.ProjectEdit,
        AclRole.Member => AtlasPermissions.TaskEdit,
        _ => AtlasPermissions.ProjectView
    };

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
}
