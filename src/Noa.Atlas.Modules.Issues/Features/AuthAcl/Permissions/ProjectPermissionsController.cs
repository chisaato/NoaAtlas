using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

[ApiController]
[Route("api")]
public sealed class ProjectPermissionsController(
    IssuesDbContext db,
    IPermissionEvaluator permissionEvaluator,
    AuthzAuditWriter auditWriter,
    TimeProvider timeProvider) : ControllerBase
{
    [HttpPut("projects/{projectId:guid}/permission-scheme")]
    [EndpointName("setProjectPermissionScheme")]
    [RequireProjectPermission(AtlasPermissions.ProjectEdit, AuthzResourceSource.RouteProjectId, "projectId")]
    [ProducesResponseType<ProjectPermissionSchemeBindingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectPermissionSchemeBindingResponse>> SetProjectPermissionScheme(
        Guid projectId,
        [FromBody] SetProjectPermissionSchemeRequest req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
        }

        string? schemeName = null;
        if (req.PermissionSchemeId.HasValue)
        {
            var scheme = await db.PermissionSchemes
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    s => s.Id == req.PermissionSchemeId.Value && (s.WorkspaceId == null || s.WorkspaceId == project.WorkspaceId),
                    ct);
            if (scheme is null)
            {
                return BadRequest(new ApiErrorResponse("invalid_permission_scheme", "指定的权限方案不存在或不属于当前工作空间。"));
            }
            schemeName = scheme.Name;
        }

        var oldSchemeId = project.PermissionSchemeId;
        project.PermissionSchemeId = req.PermissionSchemeId;
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            project.WorkspaceId,
            authCtx.Principal.PrincipalId,
            "Project",
            project.Id,
            "project.scheme_changed",
            new { OldSchemeId = oldSchemeId, NewSchemeId = req.PermissionSchemeId, NewSchemeName = schemeName },
            ct);

        var effectiveMap = await permissionEvaluator.GetEffectiveProjectSchemesBatchAsync([project.Id], ct);
        var (effectiveId, effectiveName) = effectiveMap.GetValueOrDefault(project.Id, (null, "标准团队方案"));

        return Ok(new ProjectPermissionSchemeBindingResponse(
            project.Id,
            project.PermissionSchemeId,
            effectiveId,
            effectiveName));
    }

    [HttpGet("projects/{projectId:guid}/permission-overrides")]
    [EndpointName("listProjectPermissionOverrides")]
    [RequireProjectPermission(AtlasPermissions.ProjectAccessView, AuthzResourceSource.RouteProjectId, "projectId")]
    [ProducesResponseType<IReadOnlyList<ProjectPermissionOverrideItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ProjectPermissionOverrideItemResponse>>> ListOverrides(
        Guid projectId,
        [FromQuery] Guid? principalId = null,
        CancellationToken ct = default)
    {
        var query = db.ProjectPermissionOverrides
            .AsNoTracking()
            .Include(o => o.Principal)
            .Where(o => o.ProjectId == projectId);

        if (principalId.HasValue)
        {
            query = query.Where(o => o.PrincipalId == principalId.Value);
        }

        var items = await query
            .OrderBy(o => o.PrincipalId)
            .ThenBy(o => o.PermissionKey)
            .Select(o => new ProjectPermissionOverrideItemResponse(
                o.Id,
                o.ProjectId,
                o.PrincipalId,
                o.Principal != null ? o.Principal.DisplayName : o.PrincipalId.ToString(),
                o.PermissionKey,
                o.Effect,
                o.Reason,
                o.UpdatedByPrincipalId,
                o.UpdatedAt))
            .ToListAsync(ct);

        return Ok(items);
    }

    [HttpPut("projects/{projectId:guid}/permission-overrides/{principalId:guid}")]
    [EndpointName("replaceProjectUserOverrides")]
    [RequireProjectPermission(AtlasPermissions.ProjectAccessManage, AuthzResourceSource.RouteProjectId, "projectId")]
    [ProducesResponseType<IReadOnlyList<ProjectPermissionOverrideItemResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ProjectPermissionOverrideItemResponse>>> ReplaceUserOverrides(
        Guid projectId,
        Guid principalId,
        [FromBody] ReplaceProjectUserOverridesRequest req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
        }

        var target = await db.Principals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == principalId, ct);
        if (target is null || target.Type != PrincipalType.User)
        {
            return BadRequest(new ApiErrorResponse("invalid_override_principal", "仅支持对单个用户或 Agent 设置项目级个人权限覆盖。"));
        }

        var isWsMember = await db.WorkspaceMembers
            .AsNoTracking()
            .AnyAsync(m => m.WorkspaceId == project.WorkspaceId && m.PrincipalId == principalId, ct);
        if (!isWsMember)
        {
            return BadRequest(new ApiErrorResponse("principal_not_in_workspace", "目标用户尚未加入该项目所属的工作空间。"));
        }

        var deduped = new Dictionary<string, ProjectPermissionOverrideInput>(StringComparer.Ordinal);
        foreach (var item in req.Items ?? [])
        {
            var key = item.PermissionKey?.Trim() ?? string.Empty;
            if (!PermissionCatalog.IsValidProjectPermission(key))
            {
                return BadRequest(new ApiErrorResponse("invalid_permission_key", $"无效的项目权限键：{key}"));
            }
            deduped[key] = item with { PermissionKey = key };
        }

        var existing = await db.ProjectPermissionOverrides
            .Where(o => o.ProjectId == projectId && o.PrincipalId == principalId)
            .ToListAsync(ct);

        db.ProjectPermissionOverrides.RemoveRange(existing);
        var now = timeProvider.GetUtcNow();
        foreach (var item in deduped.Values)
        {
            db.ProjectPermissionOverrides.Add(new ProjectPermissionOverride
            {
                Id = Guid.CreateVersion7(),
                ProjectId = projectId,
                PrincipalId = principalId,
                PermissionKey = item.PermissionKey,
                Effect = item.Effect,
                Reason = string.IsNullOrWhiteSpace(item.Reason) ? null : item.Reason.Trim(),
                UpdatedByPrincipalId = authCtx.Principal.PrincipalId,
                UpdatedAt = now
            });
        }

        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            project.WorkspaceId,
            authCtx.Principal.PrincipalId,
            "Project",
            projectId,
            "project.overrides_replaced",
            new
            {
                TargetPrincipalId = principalId,
                TargetDisplayName = target.DisplayName,
                Count = deduped.Count,
                Keys = deduped.Values.Select(v => $"{v.PermissionKey}:{v.Effect}").ToList()
            },
            ct);

        var updated = await db.ProjectPermissionOverrides
            .AsNoTracking()
            .Where(o => o.ProjectId == projectId && o.PrincipalId == principalId)
            .OrderBy(o => o.PermissionKey)
            .Select(o => new ProjectPermissionOverrideItemResponse(
                o.Id,
                o.ProjectId,
                o.PrincipalId,
                target.DisplayName,
                o.PermissionKey,
                o.Effect,
                o.Reason,
                o.UpdatedByPrincipalId,
                o.UpdatedAt))
            .ToListAsync(ct);

        return Ok(updated);
    }

    [HttpDelete("projects/{projectId:guid}/permission-overrides/{principalId:guid}/{permissionKey}")]
    [EndpointName("deleteProjectPermissionOverride")]
    [RequireProjectPermission(AtlasPermissions.ProjectAccessManage, AuthzResourceSource.RouteProjectId, "projectId")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteOverride(
        Guid projectId,
        Guid principalId,
        string permissionKey,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var entity = await db.ProjectPermissionOverrides
            .FirstOrDefaultAsync(o => o.ProjectId == projectId && o.PrincipalId == principalId && o.PermissionKey == permissionKey, ct);
        if (entity is null)
        {
            return NotFound(new ApiErrorResponse("override_not_found", "未找到指定的权限覆盖项。"));
        }

        var wsId = authCtx.WorkspaceId ?? await db.Projects.Where(p => p.Id == projectId).Select(p => p.WorkspaceId).FirstAsync(ct);
        db.ProjectPermissionOverrides.Remove(entity);
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            wsId,
            authCtx.Principal.PrincipalId,
            "Project",
            projectId,
            "project.override_deleted",
            new { TargetPrincipalId = principalId, PermissionKey = permissionKey },
            ct);

        return NoContent();
    }

    [HttpGet("projects/{projectId:guid}/permissions/explain")]
    [EndpointName("explainProjectPermissions")]
    [RequireProjectPermission(AtlasPermissions.ProjectView, AuthzResourceSource.RouteProjectId, "projectId")]
    [ProducesResponseType<ProjectPermissionExplainResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectPermissionExplainResponse>> Explain(
        Guid projectId,
        [FromQuery] Guid? principalId = null,
        CancellationToken ct = default)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var targetId = principalId ?? authCtx.Principal.PrincipalId;
        if (targetId != authCtx.Principal.PrincipalId)
        {
            var canViewAccess = await permissionEvaluator.EvaluateProjectAsync(
                authCtx.Principal.PrincipalId,
                projectId,
                AtlasPermissions.ProjectAccessView,
                taskActor: null,
                ct);
            if (!canViewAccess.Allowed)
            {
                return Forbid();
            }
        }

        var result = await permissionEvaluator.ExplainProjectPermissionsAsync(projectId, targetId, ct);
        if (result is null)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
        }

        return Ok(new ProjectPermissionExplainResponse(
            result.ProjectId,
            result.PrincipalId,
            result.Visibility,
            result.IsPrivateGuardActive,
            result.IsProjectOwner,
            result.EffectiveSchemeId,
            result.EffectiveSchemeName,
            result.EffectiveProjectRole,
            result.MemberGroupNames,
            result.Items.Select(i => new ProjectPermissionExplainItemResponse(
                i.PermissionKey,
                i.Category,
                i.CategoryLabel,
                i.Label,
                i.Description,
                i.RiskLevel,
                i.Allowed,
                i.Source,
                i.Reason,
                i.InheritedAllowed,
                i.InheritedSource,
                i.InheritedReason,
                i.OverrideEffect,
                i.OverrideReason,
                i.SchemeId,
                i.SchemeName,
                i.EffectiveProjectRole,
                i.MatchedGroups)).ToList()));
    }

    [HttpGet("workspaces/{workspaceId:guid}/authz-audit")]
    [EndpointName("listAuthzAuditEvents")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceAuditView, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<IReadOnlyList<AuthzAuditEventResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AuthzAuditEventResponse>>> ListAuditEvents(
        Guid workspaceId,
        [FromQuery] Guid? projectId = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, 200);
        var query = db.AuthzAuditEvents
            .AsNoTracking()
            .Include(e => e.ActorPrincipal)
            .Where(e => e.WorkspaceId == workspaceId);

        if (projectId.HasValue)
        {
            query = query.Where(e => e.TargetType == "Project" && e.TargetId == projectId.Value);
        }

        var items = await query
            .OrderByDescending(e => e.CreatedAt)
            .Take(take)
            .Select(e => new AuthzAuditEventResponse(
                e.Id,
                e.WorkspaceId,
                e.ActorPrincipalId,
                e.ActorPrincipal != null ? e.ActorPrincipal.DisplayName : null,
                e.TargetType,
                e.TargetId,
                e.Action,
                e.SummaryJson,
                e.CreatedAt))
            .ToListAsync(ct);

        return Ok(items);
    }
}
