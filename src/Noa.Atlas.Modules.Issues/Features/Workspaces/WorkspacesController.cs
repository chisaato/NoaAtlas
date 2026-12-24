using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

[ApiController]
[Route("api/workspaces")]
public sealed partial class WorkspacesController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceAccessService workspaceAccess,
    UserProvisioningService userProvisioningService,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpGet]
    [EndpointName("listWorkspaces")]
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
        var items = await db.Workspaces
            .AsNoTracking()
            .Where(w => wsIds.Contains(w.Id))
            .OrderByDescending(w => w.IsDefault)
            .ThenBy(w => w.CreatedAt)
            .Select(w => new
            {
                w.Id,
                w.Slug,
                w.Name,
                w.Description,
                w.IsDefault,
                w.OwnerPrincipalId,
                MemberCount = w.Members.Count,
                ProjectCount = w.Projects.Count,
                w.CreatedAt,
                w.UpdatedAt
            })
            .ToListAsync(ct);

        var result = items
            .Select(w => new WorkspaceResponse(
                w.Id,
                w.Slug,
                w.Name,
                w.Description,
                w.IsDefault,
                w.OwnerPrincipalId,
                roles[w.Id],
                w.MemberCount,
                w.ProjectCount,
                w.CreatedAt,
                w.UpdatedAt))
            .ToList();

        return Ok(result);
    }

    [HttpPost]
    [EndpointName("createWorkspace")]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkspaceResponse>> Create([FromBody] CreateWorkspaceRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "工作空间名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var now = timeProvider.GetUtcNow();

        var slug = NormalizeSlug(req.Slug, req.Name);
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 64 || !SlugRegex().IsMatch(slug))
        {
            return BadRequest(new ApiErrorResponse("invalid_slug", "工作空间 Slug 仅支持小写字母、数字和连字符，且长度不超过 64。"));
        }

        if (await db.Workspaces.AnyAsync(w => w.Slug == slug, ct))
        {
            return Conflict(new ApiErrorResponse("workspace_slug_conflict", $"工作空间 Slug '{slug}' 已被占用。"));
        }

        var workspace = new Workspace
        {
            Id = Guid.CreateVersion7(),
            Slug = slug,
            Name = req.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            IsDefault = false,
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
            JoinedAt = now
        });

        await userProvisioningService.EnsureDefaultScratchpadAsync(current.PrincipalId, workspace.Id, now, ct);
        await db.SaveChangesAsync(ct);

        var response = await BuildWorkspaceResponseAsync(workspace.Id, WorkspaceRole.Owner, ct);
        return Created($"/api/workspaces/{workspace.Id}", response);
    }

    [HttpGet("{idOrSlug}")]
    [EndpointName("getWorkspace")]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceResponse>> Get(string idOrSlug, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(idOrSlug, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var role = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!role.HasValue)
        {
            return Forbid();
        }

        return Ok(await BuildWorkspaceResponseAsync(workspace.Id, role.Value, ct));
    }

    [HttpPatch("{idOrSlug}")]
    [EndpointName("updateWorkspace")]
    [ProducesResponseType(typeof(WorkspaceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkspaceResponse>> Update(
        string idOrSlug,
        [FromBody] UpdateWorkspaceRequest req,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(idOrSlug, asNoTracking: false, ct);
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

        if (req.Slug is not null)
        {
            var nextSlug = req.Slug.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(nextSlug) || nextSlug.Length > 64 || !SlugRegex().IsMatch(nextSlug))
            {
                return BadRequest(new ApiErrorResponse("invalid_slug", "工作空间 Slug 仅支持小写字母、数字和连字符，且长度不超过 64。"));
            }

            if (!string.Equals(workspace.Slug, nextSlug, StringComparison.Ordinal))
            {
                if (await db.Workspaces.AnyAsync(w => w.Slug == nextSlug && w.Id != workspace.Id, ct))
                {
                    return Conflict(new ApiErrorResponse("workspace_slug_conflict", $"工作空间 Slug '{nextSlug}' 已被占用。"));
                }
                workspace.Slug = nextSlug;
            }
        }

        workspace.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        return Ok(await BuildWorkspaceResponseAsync(workspace.Id, role.Value, ct));
    }

    [HttpDelete("{idOrSlug}")]
    [EndpointName("deleteWorkspace")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(string idOrSlug, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(idOrSlug, asNoTracking: false, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        var role = await workspaceAccess.GetMemberRoleAsync(current.PrincipalId, workspace.Id, ct);
        if (!role.HasValue || role.Value < WorkspaceRole.Owner)
        {
            return Forbid();
        }

        if (workspace.IsDefault)
        {
            return BadRequest(new ApiErrorResponse("cannot_delete_default_workspace", "不能删除系统默认工作空间。"));
        }

        var totalWorkspaces = await db.Workspaces.CountAsync(ct);
        if (totalWorkspaces <= 1)
        {
            return BadRequest(new ApiErrorResponse("cannot_delete_last_workspace", "不能删除仅剩的唯一工作空间。"));
        }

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
        return NoContent();
    }

    [HttpGet("{idOrSlug}/members")]
    [EndpointName("listWorkspaceMembers")]
    [ProducesResponseType(typeof(IReadOnlyList<WorkspaceMemberResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WorkspaceMemberResponse>>> ListMembers(string idOrSlug, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(idOrSlug, asNoTracking: true, ct);
        if (workspace is null)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(current.PrincipalId, workspace.Id, WorkspaceRole.Guest, ct))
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

    [HttpPut("{idOrSlug}/members/{principalId:guid}")]
    [EndpointName("upsertWorkspaceMember")]
    [ProducesResponseType(typeof(WorkspaceMemberResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceMemberResponse>> UpsertMember(
        string idOrSlug,
        Guid principalId,
        [FromBody] UpsertWorkspaceMemberRequest req,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(idOrSlug, asNoTracking: true, ct);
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

    [HttpDelete("{idOrSlug}/members/{principalId:guid}")]
    [EndpointName("removeWorkspaceMember")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveMember(string idOrSlug, Guid principalId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var workspace = await FindWorkspaceAsync(idOrSlug, asNoTracking: true, ct);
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
        }

        db.WorkspaceMembers.Remove(existing);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<Workspace?> FindWorkspaceAsync(string idOrSlug, bool asNoTracking, CancellationToken ct)
    {
        var query = asNoTracking ? db.Workspaces.AsNoTracking() : db.Workspaces;
        var trimmed = idOrSlug.Trim();
        if (Guid.TryParse(trimmed, out var id))
        {
            return await query.FirstOrDefaultAsync(w => w.Id == id, ct);
        }

        var normalized = trimmed.ToLowerInvariant();
        return await query.FirstOrDefaultAsync(w => w.Slug == normalized, ct);
    }

    private async Task<WorkspaceResponse> BuildWorkspaceResponseAsync(Guid workspaceId, WorkspaceRole myRole, CancellationToken ct)
    {
        var w = await db.Workspaces
            .AsNoTracking()
            .Where(x => x.Id == workspaceId)
            .Select(x => new
            {
                x.Id,
                x.Slug,
                x.Name,
                x.Description,
                x.IsDefault,
                x.OwnerPrincipalId,
                MemberCount = x.Members.Count,
                ProjectCount = x.Projects.Count,
                x.CreatedAt,
                x.UpdatedAt
            })
            .FirstAsync(ct);

        return new WorkspaceResponse(
            w.Id,
            w.Slug,
            w.Name,
            w.Description,
            w.IsDefault,
            w.OwnerPrincipalId,
            myRole,
            w.MemberCount,
            w.ProjectCount,
            w.CreatedAt,
            w.UpdatedAt);
    }

    private static string NormalizeSlug(string? rawSlug, string fallbackName)
    {
        var source = string.IsNullOrWhiteSpace(rawSlug) ? fallbackName : rawSlug;
        var lowered = source.Trim().ToLowerInvariant();
        var cleaned = NonSlugCharsRegex().Replace(lowered, "-").Trim('-');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = $"ws-{Guid.CreateVersion7():N}"[..11];
        }
        return cleaned.Length > 64 ? cleaned[..64].TrimEnd('-') : cleaned;
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$")]
    private static partial Regex SlugRegex();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugCharsRegex();
}
