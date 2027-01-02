using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

[ApiController]
[Route("api/tasks")]
public sealed class TasksController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    ProjectAccessService accessService,
    TaskIdentifierResolver resolver,
    TaskService taskService,
    TaskQueryService taskQueryService,
    TaskSuggestService taskSuggestService,
    IdempotencyService idempotencyService) : ControllerBase
{
    [HttpGet]
    [EndpointName("listTasks")]
    [ProducesResponseType(typeof(TaskListPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(JqlErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskListPageResponse>> List(
        [FromQuery] string? jql,
        [FromQuery] Guid? projectId,
        [FromQuery] string? projectKey,
        [FromQuery] bool includeSubtree = true,
        [FromQuery] Guid? cycleId = null,
        [FromQuery] StateCategory? category = null,
        [FromQuery] bool readyOnly = false,
        [FromQuery] bool includeImplicit = true,
        [FromQuery] string? q = null,
        [FromQuery] int? limit = null,
        [FromQuery] string? cursor = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromQuery] bool? includeTotal = null,
        [FromQuery] int? page = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            var effectiveLimit = limit ?? CursorPagination.DefaultTaskLimit;
            return Ok(page.HasValue
                ? new TaskListPageResponse([], null, false, 0, page.Value, effectiveLimit, 0)
                : new TaskListPageResponse([], null, false, includeTotal ?? string.IsNullOrWhiteSpace(cursor) ? 0 : null));
        }

        var result = await taskQueryService.ListPageAsync(new TaskListQuery(
            current.PrincipalId,
            wsResult.Workspace.Id,
            jql,
            projectId,
            projectKey,
            includeSubtree,
            cycleId,
            category,
            readyOnly,
            includeImplicit,
            q,
            limit,
            cursor,
            sortBy,
            sortDir,
            includeTotal,
            page), ct);

        return ToQueryActionResult(result);
    }

    [HttpGet("{idOrKey}/activities")]
    [EndpointName("listTaskActivities")]
    [ProducesResponseType(typeof(TaskActivityPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskActivityPageResponse>> ListActivities(
        string idOrKey,
        [FromQuery] int? limit = null,
        [FromQuery] string? cursor = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var result = await taskQueryService.ListActivitiesAsync(idOrKey, current.PrincipalId, limit, cursor, ct);
        return ToQueryActionResult(result);
    }

    [HttpGet("suggest")]
    [EndpointName("suggestTasks")]
    [ProducesResponseType(typeof(IReadOnlyList<TaskSuggestItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<TaskSuggestItemResponse>>> Suggest(
        [FromQuery] string? q = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] int limit = 10,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<TaskSuggestItemResponse>());
        }

        var items = await taskSuggestService.SuggestAsync(
            current.PrincipalId,
            wsResult.Workspace.Id,
            q,
            projectId,
            limit,
            ct);
        return Ok(items);
    }

    [HttpGet("{idOrKey}")]
    [EndpointName("getTask")]
    [ProducesResponseType(typeof(TaskDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskDetailResponse>> GetByIdOrKey(string idOrKey, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var result = await taskQueryService.GetDetailAsync(idOrKey, current.PrincipalId, ct);
        return ToQueryActionResult(result);
    }

    [HttpPost]
    [EndpointName("createTask")]
    [ProducesResponseType(typeof(TaskDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskDetailResponse>> Create(
        [FromBody] CreateTaskRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Title))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "任务标题不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this, notFoundAsBadRequest: true) is { } wsError)
        {
            return wsError;
        }

        Guid? resolvedWorkspaceId = wsResult.Workspace?.Id;
        var idemWorkspaceId = resolvedWorkspaceId ?? Guid.Empty;

        return await idempotencyService.ExecuteAsync<TaskDetailResponse>(
            this,
            idemWorkspaceId,
            current.PrincipalId,
            "POST:/api/tasks",
            idempotencyKey,
            req,
            async innerCt =>
            {
                if (req.ProjectId.HasValue)
                {
                    if (!await accessService.HasProjectAccessAsync(current.PrincipalId, req.ProjectId.Value, AclRole.Member, innerCt))
                    {
                        return Forbid();
                    }
                }
                else if (!string.IsNullOrWhiteSpace(req.ProjectKey))
                {
                    var key = req.ProjectKey.Trim().ToUpperInvariant();
                    var targetProjectId = await db.Projects
                        .AsNoTracking()
                        .Where(p => p.KeyPrefix == key && (!resolvedWorkspaceId.HasValue || p.WorkspaceId == resolvedWorkspaceId.Value))
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefaultAsync(innerCt)
                        ?? await db.Projects
                            .AsNoTracking()
                            .Where(p => p.KeyPrefix == key)
                            .Select(p => (Guid?)p.Id)
                            .FirstOrDefaultAsync(innerCt);

                    if (targetProjectId.HasValue &&
                        !await accessService.HasProjectAccessAsync(current.PrincipalId, targetProjectId.Value, AclRole.Member, innerCt))
                    {
                        return Forbid();
                    }
                }
                else if (resolvedWorkspaceId.HasValue)
                {
                    var fallbackProjectId = await db.Projects
                        .AsNoTracking()
                        .Where(p => p.WorkspaceId == resolvedWorkspaceId.Value && p.OwnerPrincipalId == current.PrincipalId)
                        .OrderBy(p => p.IsImplicit ? 0 : 1)
                        .ThenBy(p => p.CreatedAt)
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefaultAsync(innerCt);

                    if (fallbackProjectId.HasValue &&
                        !await accessService.HasProjectAccessAsync(current.PrincipalId, fallbackProjectId.Value, AclRole.Member, innerCt))
                    {
                        return Forbid();
                    }
                }

                if (req.ParentTaskId.HasValue)
                {
                    var parentTask = await db.Tasks
                        .AsNoTracking()
                        .FirstOrDefaultAsync(t => t.Id == req.ParentTaskId.Value, innerCt);
                    if (parentTask is not null &&
                        !await accessService.HasTaskAccessAsync(current.PrincipalId, parentTask, AclRole.Viewer, innerCt))
                    {
                        return Forbid();
                    }
                }

                try
                {
                    var created = await taskService.CreateTaskAsync(new CreateTaskInput(
                        req.ProjectId,
                        req.ProjectKey,
                        req.Title,
                        req.DescriptionMd,
                        req.Emoji,
                        req.StateId,
                        req.InitialCategory,
                        req.Priority,
                        req.ParentTaskId,
                        req.AssigneePrincipalId,
                        req.CycleId,
                        resolvedWorkspaceId,
                        req.LabelIds,
                        req.Metadata), current.PrincipalId, innerCt);

                    var detail = await taskQueryService.BuildDetailResponseAsync(created, current.PrincipalId, innerCt);
                    return Ok(detail);
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(new ApiErrorResponse("invalid_request", ex.Message));
                }
            },
            ct);
    }

    [HttpPatch("{idOrKey}")]
    [EndpointName("updateTask")]
    [ProducesResponseType(typeof(TaskDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(TaskContentConflictResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskDetailResponse>> Update(string idOrKey, [FromBody] UpdateTaskRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsForResolve = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        var task = await resolver.ResolveAsync(idOrKey, wsForResolve.Workspace?.Id, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        // 仅当传入 ExpectedUpdatedAt 且修改标题或正文时执行轻乐观锁冲突检测；单标量字段继续字段级合并
        if (req.ExpectedUpdatedAt.HasValue && (req.Title is not null || req.DescriptionMd is not null))
        {
            var titleDiffers = req.Title is not null && !string.Equals(req.Title.Trim(), task.Title, StringComparison.Ordinal);
            var descDiffers = req.DescriptionMd is not null && !string.Equals(req.DescriptionMd, task.DescriptionMd ?? string.Empty, StringComparison.Ordinal);
            if ((titleDiffers || descDiffers) && task.UpdatedAt > req.ExpectedUpdatedAt.Value.AddMilliseconds(1))
            {
                var snapshot = await taskQueryService.BuildDetailResponseAsync(task, current.PrincipalId, ct);
                return Conflict(new TaskContentConflictResponse(
                    "task_content_conflict",
                    "任务标题或正文已被其他人更新，请对比后选择覆盖或采用云端版本。",
                    task.UpdatedAt,
                    task.Title,
                    task.DescriptionMd,
                    snapshot));
            }
        }

        if (req.MoveToProjectId.HasValue &&
            !await accessService.HasProjectAccessAsync(current.PrincipalId, req.MoveToProjectId.Value, AclRole.Member, ct))
        {
            return Forbid();
        }

        if (req.ParentTaskId.HasValue)
        {
            var parentTask = await db.Tasks
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == req.ParentTaskId.Value, ct);
            if (parentTask is not null &&
                !await accessService.HasTaskAccessAsync(current.PrincipalId, parentTask, AclRole.Viewer, ct))
            {
                return Forbid();
            }
        }

        var (ok, error, updated) = await taskService.UpdateTaskAsync(task, new UpdateTaskInput(
            req.Title,
            req.DescriptionMd,
            req.Emoji,
            req.StateId,
            req.TargetCategory,
            req.Resolution,
            req.Priority,
            req.SortOrder,
            req.AssigneePrincipalId,
            req.ClearAssignee,
            req.ParentTaskId,
            req.ClearParent,
            req.MoveToProjectId,
            req.NewShortKey,
            req.SummaryComment,
            req.IsAgentSummary,
            req.LabelIds,
            req.AddLabelIds,
            req.RemoveLabelIds,
            req.Metadata), current.PrincipalId, ct);

        if (!ok || updated is null)
        {
            const string transitionPrefix = "invalid_state_transition:";
            if (error is not null && error.StartsWith(transitionPrefix, StringComparison.Ordinal))
            {
                return BadRequest(new ApiErrorResponse("invalid_state_transition", error[transitionPrefix.Length..]));
            }
            return BadRequest(new ApiErrorResponse("invalid_request", error ?? "更新任务失败。"));
        }

        return await GetByIdOrKey(updated.Id.ToString(), ct);
    }

    [HttpPost("{idOrKey}/activities")]
    [EndpointName("addTaskComment")]
    [ProducesResponseType(typeof(TaskCommentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskCommentResponse>> AddComment(
        string idOrKey,
        [FromBody] AddCommentRequest req,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.ContentMd))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "评论内容不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsForResolve = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        var task = await resolver.ResolveAsync(idOrKey, wsForResolve.Workspace?.Id, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        var routeKey = $"POST:/api/tasks/{task.Id}/activities";
        var idemWorkspaceId = task.Project?.WorkspaceId ?? Guid.Empty;

        return await idempotencyService.ExecuteAsync<TaskCommentResponse>(
            this,
            idemWorkspaceId,
            current.PrincipalId,
            routeKey,
            idempotencyKey,
            req,
            async innerCt =>
            {
                var metadataJson = TaskMetadataHelper.EmptyJson;
                if (req.Metadata is { Count: > 0 } &&
                    !TaskMetadataHelper.TryMergeMetadata(null, req.Metadata, out metadataJson, out var metadataError))
                {
                    return BadRequest(new ApiErrorResponse("invalid_metadata", metadataError ?? "无效的 metadata。"));
                }

                var activity = new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = current.PrincipalId,
                    Action = "COMMENTED",
                    DetailMd = req.ContentMd.Trim(),
                    IsAgentSummary = req.IsAgentSummary || current.Kind == PrincipalKind.Agent,
                    MetadataJson = metadataJson
                };

                db.TaskActivities.Add(activity);
                task.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(innerCt);

                var coAuthor = TaskMetadataHelper.ExtractCoAuthor(activity.MetadataJson);
                var response = new TaskCommentResponse(
                    activity.Id,
                    activity.TaskId,
                    activity.ActorPrincipalId,
                    current.DisplayName,
                    activity.Action,
                    activity.DetailMd,
                    activity.IsAgentSummary,
                    activity.CreatedAt,
                    coAuthor?.Type,
                    coAuthor?.Name,
                    TaskMetadataHelper.ToDictionary(activity.MetadataJson));

                return Ok(response);
            },
            ct);
    }

    [HttpPost("{idOrKey}/projects/{projectId:guid}")]
    [EndpointName("mountTaskProject")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MountProject(string idOrKey, Guid projectId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsForResolve = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        var task = await resolver.ResolveAsync(idOrKey, wsForResolve.Workspace?.Id, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct) ||
            !await accessService.HasProjectAccessAsync(current.PrincipalId, projectId, AclRole.Member, ct))
        {
            return Forbid();
        }

        var targetProjectWorkspaceId = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.WorkspaceId)
            .FirstOrDefaultAsync(ct);

        if (!targetProjectWorkspaceId.HasValue)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到目标项目。"));
        }

        if (task.Project is not null && task.Project.WorkspaceId != targetProjectWorkspaceId.Value)
        {
            return BadRequest(new ApiErrorResponse("cross_workspace_mount_not_allowed", "不能将任务挂载到其他工作空间的项目。"));
        }

        if (task.ProjectId != projectId &&
            !await db.ProjectTasks.AnyAsync(pt => pt.ProjectId == projectId && pt.TaskId == task.Id, ct))
        {
            var targetProjectName = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => p.Name)
                .FirstOrDefaultAsync(ct);
            db.ProjectTasks.Add(new ProjectTask { ProjectId = projectId, TaskId = task.Id });
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = current.PrincipalId,
                Action = "UPDATED",
                Field = "project",
                NewValue = targetProjectName
            });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{idOrKey}/projects/{projectId:guid}")]
    [EndpointName("unmountTaskProject")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnmountProject(string idOrKey, Guid projectId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsForResolve = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        var task = await resolver.ResolveAsync(idOrKey, wsForResolve.Workspace?.Id, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        var link = await db.ProjectTasks.FirstOrDefaultAsync(pt => pt.ProjectId == projectId && pt.TaskId == task.Id, ct);
        if (link is not null)
        {
            var targetProjectName = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId)
                .Select(p => p.Name)
                .FirstOrDefaultAsync(ct);
            db.ProjectTasks.Remove(link);
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = current.PrincipalId,
                Action = "UPDATED",
                Field = "project",
                OldValue = targetProjectName
            });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{idOrKey}")]
    [EndpointName("deleteTask")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(string idOrKey, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsForResolve = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        var task = await resolver.ResolveAsync(idOrKey, wsForResolve.Workspace?.Id, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Admin, ct))
        {
            return Forbid();
        }

        db.Tasks.Remove(task);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private ActionResult<T> ToQueryActionResult<T>(TaskQueryResult<T> result)
    {
        if (result.IsForbidden)
        {
            return Forbid();
        }

        if (result.IsNotFound)
        {
            return result.Error is not null ? NotFound(result.Error) : NotFound();
        }

        if (result.IsConflict)
        {
            return result.Error is not null ? Conflict(result.Error) : Conflict();
        }

        if (result.JqlError is not null)
        {
            return BadRequest(result.JqlError);
        }

        if (result.Error is not null)
        {
            return BadRequest(result.Error);
        }

        return Ok(result.Value);
    }
}
