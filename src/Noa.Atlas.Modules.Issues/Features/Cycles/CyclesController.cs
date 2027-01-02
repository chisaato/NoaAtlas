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
using Noa.Atlas.Modules.Issues.Features.Tasks;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Cycles;

[ApiController]
[Route("api/cycles")]
public sealed class CyclesController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    ProjectAccessService accessService,
    IPermissionEvaluator permissionEvaluator,
    TaskIdentifierResolver resolver) : ControllerBase
{
    public sealed record CreateCycleRequest(string Name, string? Goal, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, bool IsActive = true);
    public sealed record AddTaskToCycleRequest(string TaskIdOrKey);

    public sealed record CycleResponse(
        Guid Id,
        Guid WorkspaceId,
        Guid OwnerPrincipalId,
        string Name,
        string? Goal,
        DateTimeOffset? StartsAt,
        DateTimeOffset? EndsAt,
        bool IsActive,
        DateTimeOffset CreatedAt,
        int TaskCount,
        int ClosedCount);

    [HttpGet]
    [EndpointName("listCycles")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(typeof(IReadOnlyList<CycleResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<CycleResponse>>> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<CycleResponse>());
        }

        var currentWorkspaceId = wsResult.Workspace.Id;
        var accessible = await accessService.GetAccessibleProjectIdsAsync(
            current.PrincipalId, AclRole.Viewer, currentWorkspaceId, ct);

        var cycles = await db.Cycles
            .AsNoTracking()
            .Where(c => c.WorkspaceId == currentWorkspaceId)
            .OrderByDescending(c => c.IsActive)
            .ThenByDescending(c => c.CreatedAt)
            .Select(c => new CycleResponse(
                c.Id,
                c.WorkspaceId,
                c.OwnerPrincipalId,
                c.Name,
                c.Goal,
                c.StartsAt,
                c.EndsAt,
                c.IsActive,
                c.CreatedAt,
                c.Tasks.Count(ctItem =>
                    accessible.Contains(ctItem.Task!.ProjectId) ||
                    ctItem.Task.ProjectLinks.Any(pl => accessible.Contains(pl.ProjectId))),
                c.Tasks.Count(ctItem =>
                    (accessible.Contains(ctItem.Task!.ProjectId) ||
                     ctItem.Task.ProjectLinks.Any(pl => accessible.Contains(pl.ProjectId))) &&
                    ctItem.Task.State!.Category == StateCategory.Closed)))
            .ToListAsync(ct);

        if (wsResult.Role == WorkspaceRole.Guest)
        {
            cycles = cycles.Where(c => c.TaskCount > 0).ToList();
        }

        return Ok(cycles);
    }

    [HttpPost]
    [EndpointName("createCycle")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceCyclesManage)]
    [ProducesResponseType(typeof(CycleResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CycleResponse>> Create([FromBody] CreateCycleRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "Cycle 名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null || wsResult.Role is null || wsResult.Role.Value < WorkspaceRole.Member)
        {
            return Forbid();
        }

        var cycle = new Cycle
        {
            WorkspaceId = wsResult.Workspace.Id,
            OwnerPrincipalId = current.PrincipalId,
            Name = req.Name.Trim(),
            Goal = req.Goal?.Trim(),
            StartsAt = req.StartsAt,
            EndsAt = req.EndsAt,
            IsActive = req.IsActive
        };

        db.Cycles.Add(cycle);
        await db.SaveChangesAsync(ct);

        // 新建的 Cycle 尚无任务，计数恒为 0；字段与 List 返回结构对齐
        return Created($"/api/cycles/{cycle.Id}", new CycleResponse(
            cycle.Id,
            cycle.WorkspaceId,
            cycle.OwnerPrincipalId,
            cycle.Name,
            cycle.Goal,
            cycle.StartsAt,
            cycle.EndsAt,
            cycle.IsActive,
            cycle.CreatedAt,
            0,
            0));
    }

    [HttpPost("{cycleId:guid}/tasks")]
    [EndpointName("addTaskToCycle")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddTask(Guid cycleId, [FromBody] AddTaskToCycleRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var cycle = await db.Cycles.FirstOrDefaultAsync(c => c.Id == cycleId, ct);
        var task = await resolver.ResolveAsync(req.TaskIdOrKey, ct);
        if (cycle is null || task is null)
        {
            return NotFound();
        }

        if (!(await permissionEvaluator.EvaluateWorkspaceAsync(current.PrincipalId, cycle.WorkspaceId, AtlasPermissions.WorkspaceCyclesManage, ct)).Allowed ||
            !(await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, task, AtlasPermissions.TaskEdit, ct)).Allowed)
        {
            return Forbid();
        }

        if (task.Project is not null && task.Project.WorkspaceId != cycle.WorkspaceId)
        {
            return BadRequest(new ApiErrorResponse("cross_workspace_cycle_task", "任务与 Cycle 必须属于同一个工作空间。"));
        }

        if (!await db.CycleTasks.AnyAsync(x => x.CycleId == cycleId && x.TaskId == task.Id, ct))
        {
            db.CycleTasks.Add(new CycleTask { CycleId = cycleId, TaskId = task.Id, SortOrder = task.SortOrder });
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = current.PrincipalId,
                Action = "UPDATED",
                Field = "cycle",
                NewValue = cycle.Name
            });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{cycleId:guid}/tasks/{idOrKey}")]
    [EndpointName("removeTaskFromCycle")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveTask(Guid cycleId, string idOrKey, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var cycle = await db.Cycles.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cycleId, ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (cycle is null || task is null)
        {
            return NotFound();
        }

        if (!(await permissionEvaluator.EvaluateWorkspaceAsync(current.PrincipalId, cycle.WorkspaceId, AtlasPermissions.WorkspaceCyclesManage, ct)).Allowed ||
            !(await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, task, AtlasPermissions.TaskEdit, ct)).Allowed)
        {
            return Forbid();
        }

        if (task.Project is not null && task.Project.WorkspaceId != cycle.WorkspaceId)
        {
            return BadRequest(new ApiErrorResponse("cross_workspace_cycle_task", "任务与 Cycle 必须属于同一个工作空间。"));
        }

        var link = await db.CycleTasks.FirstOrDefaultAsync(x => x.CycleId == cycleId && x.TaskId == task.Id, ct);
        if (link is not null)
        {
            db.CycleTasks.Remove(link);
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = current.PrincipalId,
                Action = "UPDATED",
                Field = "cycle",
                OldValue = cycle.Name
            });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }
}
