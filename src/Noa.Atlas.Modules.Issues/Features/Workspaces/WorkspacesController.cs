using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Labels;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

[ApiController]
[Route("api/workspaces")]
public sealed class WorkspacesController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceAccessService workspaceAccess,
    ProjectAccessService accessService,
    UserProvisioningService userProvisioningService,
    AuthzAuditWriter auditWriter,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpGet]
    [EndpointName("listWorkspaces")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(typeof(IReadOnlyList<WorkspaceResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<WorkspaceResponse>>> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var roles = await workspaceAccess.GetAccessibleWorkspaceRolesAsync(current.PrincipalId, ct);
        if (roles.Count == 0)
        {
            return Ok(Array.Empty<WorkspaceResponse>());
        }

        var wsIds = roles.Keys.ToList();
        var userDefaultIds = (await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.PrincipalId == current.PrincipalId && m.IsDefault && wsIds.Contains(m.WorkspaceId))
            .Select(m => m.WorkspaceId)
            .ToListAsync(ct))
            .ToHashSet();

        var items = await db.Workspaces
            .AsNoTracking()
            .Where(w => wsIds.Contains(w.Id))
            .OrderBy(w => w.CreatedAt)
            .Select(w => new
            {
                w.Id,
                w.Name,
                w.Description,
                w.OwnerPrincipalId,
                w.DefaultPermissionSchemeId,
                MemberCount = w.Members.Count,
                w.CreatedAt,
                w.UpdatedAt
            })
            .ToListAsync(ct);

        var accessibleProjectIds = await accessService.GetAccessibleProjectIdsAsync(
            current.PrincipalId,
            AclRole.Viewer,
            workspaceId: null,
            ct);

        var visibleProjectCountByWs = accessibleProjectIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await db.Projects
                .AsNoTracking()
                .Where(p => accessibleProjectIds.Contains(p.Id))
                .GroupBy(p => p.WorkspaceId)
                .Select(g => new { WorkspaceId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.WorkspaceId, x => x.Count, ct);

        var result = items
            .Select(w =>
            {
                var role = roles[w.Id];
                return new WorkspaceResponse(
                    w.Id,
                    w.Name,
                    w.Description,
                    userDefaultIds.Contains(w.Id),
                    w.OwnerPrincipalId,
                    role,
                    role == WorkspaceRole.Guest ? 0 : w.MemberCount,
                    visibleProjectCountByWs.GetValueOrDefault(w.Id, 0),
                    w.CreatedAt,
                    w.UpdatedAt,
                    w.DefaultPermissionSchemeId,
                    PermissionCatalog.GetWorkspaceRolePermissions(role));
            })
            .OrderByDescending(w => w.IsDefault)
            .ThenBy(w => w.CreatedAt)
            .ToList();

        return Ok(result);
    }

    [HttpPost]
    [EndpointName("createWorkspace")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<WorkspaceResponse>> Create([FromBody] CreateWorkspaceRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "工作空间名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var now = timeProvider.GetUtcNow();
        var hasDefault = await db.WorkspaceMembers
            .AnyAsync(m => m.PrincipalId == current.PrincipalId && m.IsDefault, ct);

        var workspace = new Workspace
        {
            Id = Guid.CreateVersion7(),
            Name = req.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            OwnerPrincipalId = current.PrincipalId,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.Workspaces.Add(workspace);
        db.WorkspaceMembers.Add(new WorkspaceMember
        {
            WorkspaceId = workspace.Id,
            PrincipalId = current.PrincipalId,
            Role = WorkspaceRole.Owner,
            IsDefault = !hasDefault,
            JoinedAt = now
        });

        await userProvisioningService.EnsureDefaultScratchpadAsync(current.PrincipalId, workspace.Id, now, ct);
        await TaskLabelsService.EnsureDefaultWorkspaceLabelsAsync(db, workspace.Id, now, ct);
        await db.SaveChangesAsync(ct);

        var response = await BuildWorkspaceResponseAsync(workspace.Id, current.PrincipalId, WorkspaceRole.Owner, ct);
        return Created($"/api/workspaces/{workspace.Id}", response);
    }

    [HttpGet("{id:guid}")]
    [EndpointName("getWorkspace")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceView, AuthzResourceSource.RouteId)]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceResponse>> Get(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var role = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!role.HasValue)
        {
            return Forbid();
        }

        return Ok(await BuildWorkspaceResponseAsync(workspace.Id, current.PrincipalId, role.Value, ct));
    }

    [HttpPut("{id:guid}/default")]
    [EndpointName("setDefaultWorkspace")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceView, AuthzResourceSource.RouteId)]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceResponse>> SetDefault(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var role = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!role.HasValue)
        {
            return Forbid();
        }

        var targetMember = await db.WorkspaceMembers
            .FirstOrDefaultAsync(m => m.WorkspaceId == workspace.Id && m.PrincipalId == current.PrincipalId, ct);
        if (targetMember is null)
        {
            return BadRequest(new ApiErrorResponse("direct_membership_required", "仅支持将直属加入的工作空间设为个人默认工作空间。"));
        }

        if (!targetMember.IsDefault)
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            // 先清除当前用户原有的默认标记并 flush，避免触发 PostgreSQL 部分唯一索引冲突
            var previousDefaults = await db.WorkspaceMembers
                .Where(m => m.PrincipalId == current.PrincipalId && m.IsDefault && m.WorkspaceId != workspace.Id)
                .ToListAsync(ct);
            if (previousDefaults.Count > 0)
            {
                foreach (var prev in previousDefaults)
                {
                    prev.IsDefault = false;
                }
                await db.SaveChangesAsync(ct);
            }

            targetMember.IsDefault = true;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return Ok(await BuildWorkspaceResponseAsync(workspace.Id, current.PrincipalId, role.Value, ct));
    }

    [HttpPatch("{id:guid}")]
    [EndpointName("updateWorkspace")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceEdit, AuthzResourceSource.RouteId)]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceResponse>> Update(
        Guid id,
        [FromBody] UpdateWorkspaceRequest req,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: false, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var role = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!role.HasValue || role.Value < WorkspaceRole.Admin)
        {
            return Forbid();
        }

        if (req.Name is not null)
        {
            if (string.IsNullOrWhiteSpace(req.Name))
            {
                return BadRequest(new ApiErrorResponse("invalid_request", "工作空间名称不能为空。"));
            }
            workspace.Name = req.Name.Trim();
        }

        if (req.Description is not null)
        {
            workspace.Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        }

        workspace.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        return Ok(await BuildWorkspaceResponseAsync(workspace.Id, current.PrincipalId, role.Value, ct));
    }

    [HttpDelete("{id:guid}")]
    [EndpointName("deleteWorkspace")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceDelete, AuthzResourceSource.RouteId)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: false, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var role = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!role.HasValue || role.Value < WorkspaceRole.Owner)
        {
            return Forbid();
        }

        var myWorkspaceCount = await db.WorkspaceMembers.CountAsync(m => m.PrincipalId == current.PrincipalId, ct);
        var totalWorkspaces = await db.Workspaces.CountAsync(ct);
        if (totalWorkspaces <= 1 || myWorkspaceCount <= 1)
        {
            return BadRequest(new ApiErrorResponse("cannot_delete_last_workspace", "不能删除仅剩的唯一工作空间。"));
        }

        // 记录将该空间设为个人默认的用户，删除后自动顺延到其最早加入的其他空间
        var affectedDefaultPrincipalIds = await db.WorkspaceMembers
            .AsNoTracking()
            .Where(m => m.WorkspaceId == workspace.Id && m.IsDefault)
            .Select(m => m.PrincipalId)
            .ToListAsync(ct);

        // 先清理 Restrict 外键关联的资源（Project ACL、Projects、Cycles），再删除 Workspace
        var projectIds = await db.Projects
            .Where(p => p.WorkspaceId == workspace.Id)
            .Select(p => p.Id)
            .ToListAsync(ct);

        if (projectIds.Count > 0)
        {
            var projectAcls = await db.AclEntries
                .Where(a => a.ResourceType == "Project" && projectIds.Contains(a.ResourceId))
                .ToListAsync(ct);
            db.AclEntries.RemoveRange(projectAcls);

            var projects = await db.Projects
                .Where(p => p.WorkspaceId == workspace.Id)
                .ToListAsync(ct);

            // 先解除父子项目的 Restrict 自引用，避免删除顺序冲突
            foreach (var p in projects)
            {
                p.ParentId = null;
            }
            await db.SaveChangesAsync(ct);

            db.Projects.RemoveRange(projects);
        }

        var cycles = await db.Cycles
            .Where(c => c.WorkspaceId == workspace.Id)
            .ToListAsync(ct);
        if (cycles.Count > 0)
        {
            db.Cycles.RemoveRange(cycles);
        }

        db.Workspaces.Remove(workspace);
        await db.SaveChangesAsync(ct);

        if (affectedDefaultPrincipalIds.Count > 0)
        {
            await ReassignDefaultWorkspacesAsync(affectedDefaultPrincipalIds, ct);
        }

        return NoContent();
    }

    [HttpGet("{id:guid}/members")]
    [EndpointName("listWorkspaceMembers")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceMembersView, AuthzResourceSource.RouteId)]
    [ProducesResponseType(typeof(IReadOnlyList<WorkspaceMemberResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WorkspaceMemberResponse>>> ListMembers(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        // Guest 仅允许通过项目上下文查看共享协作者，禁止枚举全空间成员通讯录
        if (!await workspaceAccess.HasWorkspaceAccessAsync(current.PrincipalId, workspace.Id, WorkspaceRole.Member, ct))
        {
            return Forbid();
        }

        var members = await db.WorkspaceMembers
            .AsNoTracking()
            .Include(m => m.Principal)
                .ThenInclude(p => p!.UserProfile)
            .Where(m => m.WorkspaceId == workspace.Id)
            .OrderByDescending(m => m.Role)
            .ThenBy(m => m.JoinedAt)
            .Select(m => new WorkspaceMemberResponse(
                m.WorkspaceId,
                m.PrincipalId,
                m.Principal!.Type,
                m.Principal.DisplayName,
                m.Principal.UserProfile != null ? m.Principal.UserProfile.Kind : (PrincipalKind?)null,
                m.Principal.UserProfile != null ? m.Principal.UserProfile.Username : null,
                m.Principal.UserProfile != null ? m.Principal.UserProfile.Email : null,
                m.Principal.UserProfile != null ? m.Principal.UserProfile.AvatarUrl : null,
                m.Role,
                m.InvitedByPrincipalId,
                m.JoinedAt))
            .ToListAsync(ct);

        return Ok(members);
    }

    [HttpPut("{id:guid}/members/{principalId:guid}")]
    [EndpointName("upsertWorkspaceMember")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceMembersManage, AuthzResourceSource.RouteId)]
    [ProducesResponseType(typeof(WorkspaceMemberResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceMemberResponse>> UpsertMember(
        Guid id,
        Guid principalId,
        [FromBody] UpsertWorkspaceMemberRequest req,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var actorRole = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!actorRole.HasValue || actorRole.Value < WorkspaceRole.Admin)
        {
            return Forbid();
        }

        var targetPrincipal = await db.Principals
            .AsNoTracking()
            .Include(p => p.UserProfile)
            .FirstOrDefaultAsync(p => p.Id == principalId, ct);
        if (targetPrincipal is null)
        {
            return NotFound(new ApiErrorResponse("principal_not_found", "未找到目标主体。"));
        }

        var existing = await db.WorkspaceMembers
            .FirstOrDefaultAsync(m => m.WorkspaceId == workspace.Id && m.PrincipalId == principalId, ct);

        // Admin 仅可管理 Member / Guest，不能授予或修改 Admin / Owner
        if (actorRole.Value == WorkspaceRole.Admin)
        {
            if (req.Role >= WorkspaceRole.Admin)
            {
                return Forbid();
            }
            if (existing is not null && existing.Role >= WorkspaceRole.Admin)
            {
                return Forbid();
            }
        }

        // 保护最后一位 Owner 不被降级
        if (existing is not null && existing.Role == WorkspaceRole.Owner && req.Role != WorkspaceRole.Owner)
        {
            var ownerCount = await db.WorkspaceMembers
                .CountAsync(m => m.WorkspaceId == workspace.Id && m.Role == WorkspaceRole.Owner, ct);
            if (ownerCount <= 1)
            {
                return BadRequest(new ApiErrorResponse("last_owner_protected", "工作空间至少需要保留一位 Owner。"));
            }
        }

        if (existing is null)
        {
            existing = new WorkspaceMember
            {
                WorkspaceId = workspace.Id,
                PrincipalId = principalId,
                Role = req.Role,
                InvitedByPrincipalId = current.PrincipalId,
                JoinedAt = timeProvider.GetUtcNow()
            };
            db.WorkspaceMembers.Add(existing);
        }
        else
        {
            existing.Role = req.Role;
        }

        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspace.Id,
            current.PrincipalId,
            "WorkspaceMember",
            principalId,
            "workspace.member_upserted",
            new { DisplayName = targetPrincipal.DisplayName, Role = req.Role.ToString() },
            ct);

        return Ok(new WorkspaceMemberResponse(
            existing.WorkspaceId,
            existing.PrincipalId,
            targetPrincipal.Type,
            targetPrincipal.DisplayName,
            targetPrincipal.UserProfile?.Kind,
            targetPrincipal.UserProfile?.Username,
            targetPrincipal.UserProfile?.Email,
            targetPrincipal.UserProfile?.AvatarUrl,
            existing.Role,
            existing.InvitedByPrincipalId,
            existing.JoinedAt));
    }

    [HttpDelete("{id:guid}/members/{principalId:guid}")]
    [EndpointName("removeWorkspaceMember")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveMember(Guid id, Guid principalId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(id, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var existing = await db.WorkspaceMembers
            .FirstOrDefaultAsync(m => m.WorkspaceId == workspace.Id && m.PrincipalId == principalId, ct);
        if (existing is null)
        {
            return NotFound(new ApiErrorResponse("workspace_member_not_found", "该主体不是此工作空间成员。"));
        }

        var isSelfLeave = principalId == current.PrincipalId;
        if (!isSelfLeave)
        {
            var actorRole = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
            if (!actorRole.HasValue || actorRole.Value < WorkspaceRole.Admin)
            {
                return Forbid();
            }

            if (actorRole.Value == WorkspaceRole.Admin && existing.Role >= WorkspaceRole.Admin)
            {
                return Forbid();
            }
        }

        // 保护最后一位 Owner 不被移出或主动退出
        if (existing.Role == WorkspaceRole.Owner)
        {
            var ownerCount = await db.WorkspaceMembers
                .CountAsync(m => m.WorkspaceId == workspace.Id && m.Role == WorkspaceRole.Owner, ct);
            if (ownerCount <= 1)
            {
                return BadRequest(new ApiErrorResponse("last_owner_protected", "工作空间至少需要保留一位 Owner。"));
            }
        }

        // 移出时级联清理该成员在本 Workspace 非 Owner 项目上的 acl_entries
        var nonOwnedProjectIds = await db.Projects
            .Where(p => p.WorkspaceId == workspace.Id && p.OwnerPrincipalId != principalId)
            .Select(p => p.Id)
            .ToListAsync(ct);

        if (nonOwnedProjectIds.Count > 0)
        {
            var staleAcls = await db.AclEntries
                .Where(a => a.ResourceType == "Project" &&
                            a.PrincipalId == principalId &&
                            nonOwnedProjectIds.Contains(a.ResourceId))
                .ToListAsync(ct);
            if (staleAcls.Count > 0)
            {
                db.AclEntries.RemoveRange(staleAcls);
            }

            var staleOverrides = await db.ProjectPermissionOverrides
                .Where(o => o.PrincipalId == principalId && nonOwnedProjectIds.Contains(o.ProjectId))
                .ToListAsync(ct);
            if (staleOverrides.Count > 0)
            {
                db.ProjectPermissionOverrides.RemoveRange(staleOverrides);
            }
        }

        var wasDefault = existing.IsDefault;
        var removedRole = existing.Role;
        db.WorkspaceMembers.Remove(existing);
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspace.Id,
            current.PrincipalId,
            "WorkspaceMember",
            principalId,
            isSelfLeave ? "workspace.member_left" : "workspace.member_removed",
            new { PreviousRole = removedRole.ToString(), IsSelfLeave = isSelfLeave },
            ct);

        if (wasDefault)
        {
            await ReassignDefaultWorkspacesAsync([principalId], ct);
        }

        return NoContent();
    }

    private async Task ReassignDefaultWorkspacesAsync(IReadOnlyCollection<Guid> principalIds, CancellationToken ct)
    {
        var changed = false;
        foreach (var principalId in principalIds)
        {
            var hasDefault = await db.WorkspaceMembers
                .AnyAsync(m => m.PrincipalId == principalId && m.IsDefault, ct);
            if (hasDefault)
            {
                continue;
            }

            var fallback = await db.WorkspaceMembers
                .Where(m => m.PrincipalId == principalId)
                .OrderBy(m => m.JoinedAt)
                .ThenBy(m => m.WorkspaceId)
                .FirstOrDefaultAsync(ct);
            if (fallback is not null)
            {
                fallback.IsDefault = true;
                changed = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<Workspace?> FindWorkspaceAsync(Guid id, bool asNoTracking, CancellationToken ct)
    {
        var query = asNoTracking ? db.Workspaces.AsNoTracking() : db.Workspaces;
        return await query.FirstOrDefaultAsync(w => w.Id == id, ct);
    }

    private async Task<WorkspaceResponse> BuildWorkspaceResponseAsync(
        Guid workspaceId,
        Guid currentPrincipalId,
        WorkspaceRole myRole,
        CancellationToken ct)
    {
        var visibleProjectCount = (await accessService.GetAccessibleProjectIdsAsync(
            currentPrincipalId,
            AclRole.Viewer,
            workspaceId,
            ct)).Count;

        var w = await db.Workspaces
            .AsNoTracking()
            .Where(x => x.Id == workspaceId)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Description,
                x.OwnerPrincipalId,
                x.DefaultPermissionSchemeId,
                IsDefault = x.Members.Any(m => m.PrincipalId == currentPrincipalId && m.IsDefault),
                MemberCount = x.Members.Count,
                x.CreatedAt,
                x.UpdatedAt
            })
            .FirstAsync(ct);

        return new WorkspaceResponse(
            w.Id,
            w.Name,
            w.Description,
            w.IsDefault,
            w.OwnerPrincipalId,
            myRole,
            myRole == WorkspaceRole.Guest ? 0 : w.MemberCount,
            visibleProjectCount,
            w.CreatedAt,
            w.UpdatedAt,
            w.DefaultPermissionSchemeId,
            PermissionCatalog.GetWorkspaceRolePermissions(myRole));
    }
}
