using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Tasks;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

[ApiController]
[Route("api")]
public sealed class StarMapController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    ProjectAccessService accessService,
    IPermissionEvaluator permissionEvaluator,
    TaskIdentifierResolver resolver,
    TaskLinkService taskLinkService,
    StarMapConstellationService constellationService,
    StarMapSnapshotService snapshotService) : ControllerBase
{
    public sealed record CreateLinkRequest(
        string TargetIdOrKey,
        TaskLinkType? LinkType = null,
        string? LinkTypeKey = null,
        TaskLinkDirection? Direction = null);

    public sealed record TaskLinkResponse(
        Guid SourceTaskId,
        Guid TargetTaskId,
        TaskLinkType LinkType,
        Guid LinkTypeDefinitionId,
        string LinkTypeKey,
        string OutwardLabel,
        string InwardLabel,
        TaskLinkSemantics Semantics,
        TaskLinkDirection Direction);

    [HttpGet("starmap")]
    [EndpointName("getStarMapConstellation")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType<StarMapConstellationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StarMapConstellationResponse>> GetConstellation(
        [FromQuery] Guid? projectId,
        [FromQuery] Guid? cycleId,
        [FromQuery] string? rootTask,
        [FromQuery] bool includeClosed = false,
        [FromQuery] int? maxNodes = null,
        [FromQuery] int? maxDepth = null,
        [FromQuery] string? mode = null,
        [FromQuery] int? maxFanoutPerNode = null,
        [FromQuery] int? windowDays = null,
        [FromQuery] bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(mode)
            ? (!string.IsNullOrWhiteSpace(rootTask) ? StarMapConstellationService.ModeFocus : StarMapConstellationService.ModeOverview)
            : mode.Trim().ToLowerInvariant();

        if (normalizedMode is not (StarMapConstellationService.ModeFocus or StarMapConstellationService.ModeOverview))
        {
            return BadRequest(new ApiErrorResponse("invalid_starmap_mode", "mode 仅支持 focus 或 overview。"));
        }

        if (normalizedMode == StarMapConstellationService.ModeFocus && string.IsNullOrWhiteSpace(rootTask))
        {
            return BadRequest(new ApiErrorResponse("invalid_starmap_scope", "focus 模式必须指定 rootTask。"));
        }

        if (!projectId.HasValue && !cycleId.HasValue && string.IsNullOrWhiteSpace(rootTask))
        {
            return BadRequest(new ApiErrorResponse("invalid_starmap_scope", "星图查询必须指定范围（projectId、cycleId 或 rootTask）。"));
        }

        if (maxNodes.HasValue && (maxNodes.Value < 1 || maxNodes.Value > StarMapConstellationService.HardMaxNodes))
        {
            return BadRequest(new ApiErrorResponse("invalid_max_nodes", $"maxNodes 必须在 1 到 {StarMapConstellationService.HardMaxNodes} 之间。"));
        }

        if (maxDepth.HasValue && (maxDepth.Value < 1 || maxDepth.Value > StarMapConstellationService.HardMaxDepth))
        {
            return BadRequest(new ApiErrorResponse("invalid_max_depth", $"maxDepth 必须在 1 到 {StarMapConstellationService.HardMaxDepth} 之间。"));
        }

        if (maxFanoutPerNode.HasValue && (maxFanoutPerNode.Value < 1 || maxFanoutPerNode.Value > StarMapConstellationService.HardMaxFanoutPerNode))
        {
            return BadRequest(new ApiErrorResponse("invalid_max_fanout", $"maxFanoutPerNode 必须在 1 到 {StarMapConstellationService.HardMaxFanoutPerNode} 之间。"));
        }

        if (windowDays.HasValue && (windowDays.Value < 0 || windowDays.Value > StarMapConstellationService.HardWindowDays))
        {
            return BadRequest(new ApiErrorResponse("invalid_window_days", $"windowDays 必须在 0 到 {StarMapConstellationService.HardWindowDays} 之间。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(new StarMapConstellationResponse([], [], Mode: normalizedMode));
        }

        var currentWorkspaceId = wsResult.Workspace.Id;
        var accessible = await accessService.GetAccessibleProjectIdsAsync(
            current.PrincipalId, AclRole.Viewer, currentWorkspaceId, ct);

        // 显式指定的项目必须可见，否则返回 403 而非静默空图
        if (projectId.HasValue && !accessible.Contains(projectId.Value))
        {
            return Forbid();
        }

        // 显式指定的 Cycle 必须存在且属于当前 Workspace，否则返回 404 而非静默空图
        if (cycleId.HasValue && !await db.Cycles.AnyAsync(c => c.Id == cycleId.Value && c.WorkspaceId == currentWorkspaceId, ct))
        {
            return NotFound(new ApiErrorResponse("cycle_not_found", "指定的 Cycle 不存在。"));
        }

        Guid? rootId = null;
        if (!string.IsNullOrWhiteSpace(rootTask))
        {
            var resolved = await resolver.ResolveAsync(rootTask, currentWorkspaceId, ct);
            if (resolved is null)
            {
                return NotFound(new ApiErrorResponse("task_not_found", "未找到指定的根任务。"));
            }
            if (!await accessService.HasTaskAccessAsync(current.PrincipalId, resolved, AclRole.Viewer, ct))
            {
                return Forbid();
            }
            rootId = resolved.Id;
        }

        if (normalizedMode == StarMapConstellationService.ModeOverview)
        {
            var overview = await snapshotService.GetOrRequestOverviewAsync(
                accessible,
                currentWorkspaceId,
                current.PrincipalId,
                current.IsInstanceAdmin,
                projectId,
                cycleId,
                includeClosed,
                maxNodes ?? StarMapConstellationService.DefaultMaxNodes,
                windowDays ?? StarMapConstellationService.DefaultWindowDays,
                forceRefresh,
                ct);
            return Ok(overview);
        }

        var graph = await constellationService.BuildConstellationAsync(
            accessible,
            projectId,
            cycleId,
            rootId,
            ct,
            includeClosed,
            maxNodes ?? StarMapConstellationService.DefaultMaxNodes,
            maxDepth ?? StarMapConstellationService.DefaultMaxDepth,
            normalizedMode,
            maxFanoutPerNode ?? StarMapConstellationService.DefaultMaxFanoutPerNode,
            windowDays ?? StarMapConstellationService.DefaultWindowDays,
            forceRefresh,
            currentWorkspaceId,
            current.PrincipalId);
        return Ok(graph);
    }

    [HttpPost("starmap/overview/refresh")]
    [EndpointName("refreshStarMapOverview")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType<StarMapSnapshotStatusResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StarMapSnapshotStatusResponse>> RefreshOverview(
        [FromBody] StarMapOverviewRefreshRequest req,
        CancellationToken ct = default)
    {
        if (!req.ProjectId.HasValue && !req.CycleId.HasValue)
        {
            return BadRequest(new ApiErrorResponse("invalid_starmap_scope", "全览星图刷新必须指定范围（projectId 或 cycleId）。"));
        }

        if (req.MaxNodes.HasValue && (req.MaxNodes.Value < 1 || req.MaxNodes.Value > StarMapConstellationService.HardMaxNodes))
        {
            return BadRequest(new ApiErrorResponse("invalid_max_nodes", $"maxNodes 必须在 1 到 {StarMapConstellationService.HardMaxNodes} 之间。"));
        }

        if (req.WindowDays.HasValue && (req.WindowDays.Value < 0 || req.WindowDays.Value > StarMapConstellationService.HardWindowDays))
        {
            return BadRequest(new ApiErrorResponse("invalid_window_days", $"windowDays 必须在 0 到 {StarMapConstellationService.HardWindowDays} 之间。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return BadRequest(new ApiErrorResponse("workspace_required", "未找到当前 Workspace。"));
        }

        var currentWorkspaceId = wsResult.Workspace.Id;
        var accessible = await accessService.GetAccessibleProjectIdsAsync(
            current.PrincipalId, AclRole.Viewer, currentWorkspaceId, ct);

        if (req.ProjectId.HasValue && !accessible.Contains(req.ProjectId.Value))
        {
            return Forbid();
        }

        if (req.CycleId.HasValue && !await db.Cycles.AnyAsync(c => c.Id == req.CycleId.Value && c.WorkspaceId == currentWorkspaceId, ct))
        {
            return NotFound(new ApiErrorResponse("cycle_not_found", "指定的 Cycle 不存在。"));
        }

        var status = await snapshotService.EnqueueRefreshAsync(
            accessible,
            currentWorkspaceId,
            current.PrincipalId,
            current.IsInstanceAdmin,
            req.ProjectId,
            req.CycleId,
            req.IncludeClosed,
            req.MaxNodes ?? StarMapConstellationService.DefaultMaxNodes,
            req.WindowDays ?? StarMapConstellationService.DefaultWindowDays,
            ct);
        return Accepted(status);
    }

    [HttpPost("tasks/{idOrKey}/links")]
    [EndpointName("addTaskLink")]
    [RequireTaskPermission(AtlasPermissions.TaskLinksManage)]
    [ProducesResponseType(typeof(TaskLinkResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskLinkResponse>> AddLink(string idOrKey, [FromBody] CreateLinkRequest req, CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var current = authCtx.Principal;
        var source = authCtx.Task!;
        var target = await resolver.ResolveAsync(req.TargetIdOrKey, source.WorkspaceId, ct);
        if (target is null)
        {
            return NotFound(new ApiErrorResponse("task_not_found", "未找到源任务或目标任务。"));
        }

        if (!(await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, target, AtlasPermissions.TaskLinksManage, ct)).Allowed)
        {
            return Forbid();
        }

        var (ok, error, created) = await taskLinkService.AddLinkAsync(
            source.Id,
            target.Id,
            req.LinkTypeKey,
            req.LinkType,
            req.Direction ?? TaskLinkDirection.Outward,
            current.PrincipalId,
            ct);
        if (!ok || created is null)
        {
            return BadRequest(new ApiErrorResponse("invalid_link", error ?? "无法创建任务关联。"));
        }

        var effectiveDirection = created.Semantics == TaskLinkSemantics.Symmetric
            ? TaskLinkDirection.Symmetric
            : created.SourceTaskId == source.Id
                ? TaskLinkDirection.Outward
                : TaskLinkDirection.Inward;

        return Ok(new TaskLinkResponse(
            created.SourceTaskId,
            created.TargetTaskId,
            created.LinkType,
            created.LinkTypeDefinitionId,
            created.LinkTypeKey,
            created.OutwardLabel,
            created.InwardLabel,
            created.Semantics,
            effectiveDirection));
    }

    [HttpDelete("tasks/{idOrKey}/links")]
    [EndpointName("removeTaskLink")]
    [RequireTaskPermission(AtlasPermissions.TaskLinksManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveLink(
        string idOrKey,
        [FromQuery] string targetIdOrKey,
        [FromQuery] TaskLinkType? linkType = null,
        [FromQuery] string? linkTypeKey = null,
        [FromQuery] TaskLinkDirection? direction = null,
        CancellationToken ct = default)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var current = authCtx.Principal;
        var source = authCtx.Task!;
        var target = await resolver.ResolveAsync(targetIdOrKey, source.WorkspaceId, ct);
        if (target is null)
        {
            return NotFound(new ApiErrorResponse("task_not_found", "未找到源任务或目标任务。"));
        }

        if (!(await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, target, AtlasPermissions.TaskLinksManage, ct)).Allowed)
        {
            return Forbid();
        }

        var removed = await taskLinkService.RemoveLinkAsync(
            source.Id,
            target.Id,
            linkTypeKey,
            linkType,
            direction,
            current.PrincipalId,
            ct);
        return removed
            ? NoContent()
            : NotFound(new ApiErrorResponse("link_not_found", "未找到指定的任务关联。"));
    }
}
