using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Jql;
using Noa.Atlas.Modules.Issues.Features.Labels;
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
    TaskLabelsService taskLabelsService,
    JqlCompiler jqlCompiler,
    IdempotencyService idempotencyService) : ControllerBase
{
    public sealed record CreateTaskRequest(
        Guid? ProjectId,
        string? ProjectKey,
        string Title,
        string? DescriptionMd,
        string? Emoji,
        Guid? StateId,
        StateCategory? InitialCategory,
        TaskPriority Priority = TaskPriority.Medium,
        Guid? ParentTaskId = null,
        Guid? AssigneePrincipalId = null,
        Guid? CycleId = null,
        IReadOnlyList<Guid>? LabelIds = null);

    public sealed record UpdateTaskRequest(
        string? Title,
        string? DescriptionMd,
        string? Emoji,
        Guid? StateId,
        StateCategory? TargetCategory,
        TaskResolution? Resolution,
        TaskPriority? Priority,
        double? SortOrder,
        Guid? AssigneePrincipalId,
        bool ClearAssignee = false,
        Guid? ParentTaskId = null,
        bool ClearParent = false,
        Guid? MoveToProjectId = null,
        string? NewShortKey = null,
        string? SummaryComment = null,
        bool IsAgentSummary = false,
        DateTimeOffset? ExpectedUpdatedAt = null,
        IReadOnlyList<Guid>? LabelIds = null,
        IReadOnlyList<Guid>? AddLabelIds = null,
        IReadOnlyList<Guid>? RemoveLabelIds = null);

    public sealed record TaskContentConflictResponse(
        string Code,
        string Error,
        DateTimeOffset ServerUpdatedAt,
        string ServerTitle,
        string? ServerDescriptionMd,
        TaskDetailResponse Task);

    public sealed record AddCommentRequest(string ContentMd, bool IsAgentSummary = false);

    public sealed record JqlErrorResponse(
        string Code,
        string Error,
        int Line,
        int Column,
        IReadOnlyList<string> SupportedFields);

    public sealed record TaskListItemResponse(
        Guid Id,
        long Number,
        string DisplayKey,
        Guid ProjectId,
        string ProjectName,
        string? ProjectPrefix,
        bool IsImplicitProject,
        Guid NamespaceProjectId,
        int SeqNum,
        string? ShortKey,
        Guid? ParentTaskId,
        string? ParentKey,
        Guid StateId,
        string StateName,
        StateCategory StateCategory,
        string StateColor,
        TaskResolution Resolution,
        string Title,
        string? DescriptionMd,
        string? Emoji,
        TaskPriority Priority,
        double SortOrder,
        Guid? AssigneePrincipalId,
        string? AssigneeName,
        PrincipalKind? AssigneeKind,
        Guid CreatorPrincipalId,
        int ChildTotal,
        int ChildDone,
        int UnresolvedBlockerCount,
        bool IsReady,
        IReadOnlyList<Guid> CycleIds,
        IReadOnlyList<Guid> MountedProjectIds,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        DateTimeOffset? ClosedAt,
        IReadOnlyList<TaskLabelBadgeDto>? Labels = null);

    public sealed record TaskChildSummaryResponse(
        Guid Id,
        long Number,
        string? ShortKey,
        string DisplayKey,
        string Title,
        string StateName,
        StateCategory StateCategory,
        string StateColor,
        TaskPriority Priority);

    public sealed record TaskLinkDetailResponse(
        Guid SourceTaskId,
        string SourceKey,
        string SourceTitle,
        StateCategory SourceCategory,
        Guid TargetTaskId,
        string TargetKey,
        string TargetTitle,
        StateCategory TargetCategory,
        TaskLinkType LinkType,
        Guid LinkTypeDefinitionId,
        string LinkTypeKey,
        string LinkTypeName,
        TaskLinkSemantics Semantics,
        string OutwardLabel,
        string InwardLabel,
        string Color,
        TaskLinkDirection Direction,
        string PerspectiveLabel,
        Guid CounterpartTaskId,
        string CounterpartKey,
        string CounterpartTitle,
        StateCategory CounterpartCategory);

    public sealed record TaskActivityResponse(
        Guid Id,
        Guid ActorPrincipalId,
        string ActorName,
        PrincipalKind? ActorKind,
        string Action,
        string? Field,
        string? OldValue,
        string? NewValue,
        string? DetailMd,
        bool IsAgentSummary,
        DateTimeOffset CreatedAt,
        string? CoAuthorType = null,
        string? CoAuthorName = null);

    public sealed record TaskDetailResponse(
        Guid Id,
        long Number,
        string DisplayKey,
        Guid ProjectId,
        string? ProjectName,
        string? ProjectPrefix,
        bool IsImplicitProject,
        Guid NamespaceProjectId,
        int SeqNum,
        string? ShortKey,
        IReadOnlyList<string> Aliases,
        Guid? ParentTaskId,
        string? ParentKey,
        string? ParentTitle,
        Guid StateId,
        string? StateName,
        StateCategory? StateCategory,
        string? StateColor,
        TaskResolution Resolution,
        string Title,
        string? DescriptionMd,
        string? Emoji,
        TaskPriority Priority,
        double SortOrder,
        Guid? AssigneePrincipalId,
        string? AssigneeName,
        PrincipalKind? AssigneeKind,
        Guid CreatorPrincipalId,
        int ChildTotal,
        int ChildDone,
        int UnresolvedBlockerCount,
        bool IsReady,
        IReadOnlyList<Guid> CycleIds,
        IReadOnlyList<Guid> MountedProjectIds,
        IReadOnlyList<TaskChildSummaryResponse> Children,
        IReadOnlyList<TaskLinkDetailResponse> Links,
        IReadOnlyList<TaskActivityResponse> Activities,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        DateTimeOffset? ClosedAt,
        bool ActivitiesHasMore = false,
        string? ActivitiesNextCursor = null,
        IReadOnlyList<TaskLabelBadgeDto>? Labels = null);

    public sealed record TaskListPageResponse(
        IReadOnlyList<TaskListItemResponse> Items,
        string? NextCursor,
        bool HasMore,
        int? TotalCount = null);

    public sealed record TaskActivityPageResponse(
        IReadOnlyList<TaskActivityResponse> Items,
        string? NextCursor,
        bool HasMore,
        int? TotalCount = null);

    public sealed record TaskCommentResponse(
        Guid Id,
        Guid TaskId,
        Guid ActorPrincipalId,
        string ActorName,
        string Action,
        string? DetailMd,
        bool IsAgentSummary,
        DateTimeOffset CreatedAt,
        string? CoAuthorType = null,
        string? CoAuthorName = null);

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
        CancellationToken ct = default)
    {
        if (limit.HasValue && (limit.Value < 1 || limit.Value > CursorPagination.MaxTaskLimit))
        {
            return BadRequest(new ApiErrorResponse("invalid_limit", $"limit 必须在 1 到 {CursorPagination.MaxTaskLimit} 之间。"));
        }

        var effectiveLimit = limit ?? CursorPagination.DefaultTaskLimit;
        var normalizedSortBy = (sortBy ?? "updatedAt").Trim().ToLowerInvariant();
        if (normalizedSortBy is not ("updatedat" or "createdat" or "number"))
        {
            return BadRequest(new ApiErrorResponse("invalid_sort_by", "sortBy 仅支持 updatedAt、createdAt 或 number。"));
        }

        var normalizedSortDir = (sortDir ?? "desc").Trim().ToLowerInvariant();
        if (normalizedSortDir is not ("desc" or "asc"))
        {
            return BadRequest(new ApiErrorResponse("invalid_sort_dir", "sortDir 仅支持 desc 或 asc。"));
        }

        CursorPagination.TaskCursorPayload? parsedCursor = null;
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            if (!CursorPagination.TryDecode<CursorPagination.TaskCursorPayload>(cursor, out parsedCursor) ||
                parsedCursor is null ||
                !string.Equals(parsedCursor.SortBy, normalizedSortBy, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(parsedCursor.SortDir, normalizedSortDir, StringComparison.OrdinalIgnoreCase) ||
                ((normalizedSortBy is "updatedat" or "createdat") && !parsedCursor.Timestamp.HasValue) ||
                (normalizedSortBy == "number" && !parsedCursor.Number.HasValue))
            {
                return BadRequest(new ApiErrorResponse("invalid_cursor", "无效或与当前排序不匹配的分页游标。"));
            }
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(new TaskListPageResponse([], null, false, includeTotal ?? (parsedCursor is null) ? 0 : null));
        }

        var currentWorkspaceId = wsResult.Workspace.Id;
        var accessibleIds = await accessService.GetAccessibleProjectIdsAsync(
            current.PrincipalId, AclRole.Viewer, currentWorkspaceId, ct);

        var query = db.Tasks
            .AsNoTracking()
            .Where(t => accessibleIds.Contains(t.ProjectId) ||
                        t.ProjectLinks.Any(pl => accessibleIds.Contains(pl.ProjectId)));

        if (!string.IsNullOrWhiteSpace(jql))
        {
            try
            {
                var expr = await jqlCompiler.CompileAsync(jql, current.PrincipalId, currentWorkspaceId, ct);
                query = query.Where(expr);
            }
            catch (JqlParseException ex)
            {
                return BadRequest(new JqlErrorResponse(
                    "invalid_jql",
                    ex.Message,
                    ex.Line,
                    ex.Column,
                    JqlCompiler.SupportedFields));
            }
        }

        if (!includeImplicit && !projectId.HasValue && string.IsNullOrWhiteSpace(projectKey))
        {
            query = query.Where(t => !t.Project!.IsImplicit);
        }

        if (projectId.HasValue || !string.IsNullOrWhiteSpace(projectKey))
        {
            Guid? rootProjectId = projectId;
            if (!rootProjectId.HasValue && !string.IsNullOrWhiteSpace(projectKey))
            {
                var norm = projectKey.Trim().ToUpperInvariant();
                rootProjectId = await db.Projects
                    .AsNoTracking()
                    .Where(p => accessibleIds.Contains(p.Id) && p.KeyPrefix == norm)
                    .Select(p => (Guid?)p.Id)
                    .FirstOrDefaultAsync(ct);

                if (!rootProjectId.HasValue)
                {
                    return Ok(new TaskListPageResponse([], null, false, includeTotal ?? (parsedCursor is null) ? 0 : null));
                }
            }

            if (rootProjectId.HasValue)
            {
                if (!accessibleIds.Contains(rootProjectId.Value))
                {
                    return Forbid();
                }

                HashSet<Guid> targetSet;
                if (includeSubtree)
                {
                    var all = await db.Projects
                        .AsNoTracking()
                        .Where(p => accessibleIds.Contains(p.Id))
                        .Select(p => new { p.Id, Path = p.Path.ToString() })
                        .ToListAsync(ct);

                    var rootPath = all.FirstOrDefault(p => p.Id == rootProjectId.Value)?.Path;
                    targetSet = rootPath is null
                        ? [rootProjectId.Value]
                        : all.Where(p => p.Path == rootPath || p.Path.StartsWith(rootPath + ".", StringComparison.Ordinal))
                             .Select(p => p.Id)
                             .ToHashSet();
                }
                else
                {
                    targetSet = [rootProjectId.Value];
                }

                query = query.Where(t => targetSet.Contains(t.ProjectId) || t.ProjectLinks.Any(pl => targetSet.Contains(pl.ProjectId)));
            }
        }

        if (cycleId.HasValue)
        {
            query = query.Where(t => t.CycleLinks.Any(cl => cl.CycleId == cycleId.Value));
        }

        if (category.HasValue)
        {
            query = query.Where(t => t.State!.Category == category.Value);
        }

        if (readyOnly)
        {
            query = query.Where(t =>
                t.State!.Category != StateCategory.Closed &&
                !db.TaskLinks.Any(l =>
                    l.TargetTaskId == t.Id &&
                    l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking &&
                    l.SourceTask!.State!.Category != StateCategory.Closed));
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            var numCandidate = term.TrimStart('#');
            if (long.TryParse(numCandidate, out var num))
            {
                query = query.Where(t => t.Number == num || EF.Functions.ILike(t.Title, $"%{term}%"));
            }
            else
            {
                query = query.Where(t =>
                    EF.Functions.ILike(t.Title, $"%{term}%") ||
                    (t.ShortKey != null && EF.Functions.ILike(t.ShortKey, $"%{term}%")) ||
                    (t.DescriptionMd != null && EF.Functions.ILike(t.DescriptionMd, $"%{term}%")));
            }
        }

        var shouldComputeTotal = includeTotal ?? (parsedCursor is null);
        int? totalCount = shouldComputeTotal ? await query.CountAsync(ct) : null;

        if (parsedCursor is not null)
        {
            var cursorId = parsedCursor.Id;
            if (normalizedSortBy == "updatedat" && parsedCursor.Timestamp.HasValue)
            {
                var ts = parsedCursor.Timestamp.Value;
                query = normalizedSortDir == "desc"
                    ? query.Where(t => t.UpdatedAt < ts || (t.UpdatedAt == ts && t.Id.CompareTo(cursorId) < 0))
                    : query.Where(t => t.UpdatedAt > ts || (t.UpdatedAt == ts && t.Id.CompareTo(cursorId) > 0));
            }
            else if (normalizedSortBy == "createdat" && parsedCursor.Timestamp.HasValue)
            {
                var ts = parsedCursor.Timestamp.Value;
                query = normalizedSortDir == "desc"
                    ? query.Where(t => t.CreatedAt < ts || (t.CreatedAt == ts && t.Id.CompareTo(cursorId) < 0))
                    : query.Where(t => t.CreatedAt > ts || (t.CreatedAt == ts && t.Id.CompareTo(cursorId) > 0));
            }
            else if (normalizedSortBy == "number" && parsedCursor.Number.HasValue)
            {
                var numVal = parsedCursor.Number.Value;
                query = normalizedSortDir == "desc"
                    ? query.Where(t => t.Number < numVal || (t.Number == numVal && t.Id.CompareTo(cursorId) < 0))
                    : query.Where(t => t.Number > numVal || (t.Number == numVal && t.Id.CompareTo(cursorId) > 0));
            }
        }

        IOrderedQueryable<TaskItem> orderedQuery = (normalizedSortBy, normalizedSortDir) switch
        {
            ("updatedat", "asc") => query.OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id),
            ("createdat", "desc") => query.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id),
            ("createdat", "asc") => query.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id),
            ("number", "desc") => query.OrderByDescending(t => t.Number).ThenByDescending(t => t.Id),
            ("number", "asc") => query.OrderBy(t => t.Number).ThenBy(t => t.Id),
            _ => query.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Id)
        };

        var items = await orderedQuery
            .Take(effectiveLimit + 1)
            .Select(t => new
            {
                t.Id,
                t.Number,
                t.ProjectId,
                ProjectName = t.Project!.Name,
                ProjectPrefix = t.Project.KeyPrefix,
                IsImplicitProject = t.Project.IsImplicit,
                t.NamespaceProjectId,
                t.SeqNum,
                t.ShortKey,
                t.ParentTaskId,
                ParentProjectId = t.ParentTask != null ? (Guid?)t.ParentTask.ProjectId : null,
                ParentShortKey = t.ParentTask != null ? t.ParentTask.ShortKey : null,
                ParentNumber = t.ParentTask != null ? (long?)t.ParentTask.Number : null,
                t.StateId,
                StateName = t.State!.Name,
                StateCategory = t.State.Category,
                StateColor = t.State.Color,
                t.Resolution,
                t.Title,
                t.DescriptionMd,
                t.Emoji,
                t.Priority,
                t.SortOrder,
                t.AssigneePrincipalId,
                AssigneeName = t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null,
                AssigneeKind = t.AssigneePrincipal != null && t.AssigneePrincipal.UserProfile != null
                    ? t.AssigneePrincipal.UserProfile.Kind
                    : (PrincipalKind?)null,
                t.CreatorPrincipalId,
                ChildTotal = t.ChildTasks.Count,
                ChildDone = t.ChildTasks.Count(c => c.State!.Category == StateCategory.Closed),
                CycleIds = t.CycleLinks.Select(cl => cl.CycleId).ToList(),
                MountedProjectIds = t.ProjectLinks.Select(pl => pl.ProjectId).ToList(),
                t.CreatedAt,
                t.UpdatedAt,
                t.ClosedAt
            })
            .ToListAsync(ct);

        var hasMore = items.Count > effectiveLimit;
        if (hasMore)
        {
            items = items.Take(effectiveLimit).ToList();
        }

        var pageIds = items.Select(i => i.Id).ToHashSet();
        var blockedTaskIds = pageIds.Count == 0
            ? new Dictionary<Guid, int>()
            : (await db.TaskLinks
                .AsNoTracking()
                .Where(l => pageIds.Contains(l.TargetTaskId) &&
                            l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking &&
                            l.SourceTask!.State!.Category != StateCategory.Closed)
                .GroupBy(l => l.TargetTaskId)
                .Select(g => new { TaskId = g.Key, Count = g.Count() })
                .ToListAsync(ct))
                .ToDictionary(x => x.TaskId, x => x.Count);

        var labelsByTask = await taskLabelsService.LoadBadgesForTasksAsync(pageIds, ct);

        var projected = items
            .Select(i =>
            {
                var blockers = blockedTaskIds.GetValueOrDefault(i.Id, 0);
                return new TaskListItemResponse(
                    i.Id,
                    i.Number,
                    i.ShortKey ?? $"#{i.Number}",
                    i.ProjectId,
                    i.ProjectName,
                    i.ProjectPrefix,
                    i.IsImplicitProject,
                    i.NamespaceProjectId,
                    i.SeqNum,
                    i.ShortKey,
                    i.ParentTaskId,
                    i.ParentProjectId.HasValue && accessibleIds.Contains(i.ParentProjectId.Value)
                        ? (i.ParentShortKey ?? $"#{i.ParentNumber}")
                        : null,
                    i.StateId,
                    i.StateName,
                    i.StateCategory,
                    i.StateColor,
                    i.Resolution,
                    i.Title,
                    i.DescriptionMd,
                    i.Emoji,
                    i.Priority,
                    i.SortOrder,
                    i.AssigneePrincipalId,
                    i.AssigneeName,
                    i.AssigneeKind,
                    i.CreatorPrincipalId,
                    i.ChildTotal,
                    i.ChildDone,
                    blockers,
                    i.StateCategory != StateCategory.Closed && blockers == 0,
                    i.CycleIds,
                    i.MountedProjectIds,
                    i.CreatedAt,
                    i.UpdatedAt,
                    i.ClosedAt,
                    labelsByTask.GetValueOrDefault(i.Id, []));
            })
            .ToList();

        string? nextCursor = null;
        if (hasMore && projected.Count > 0)
        {
            var last = projected[^1];
            nextCursor = CursorPagination.Encode(new CursorPagination.TaskCursorPayload(
                normalizedSortBy,
                normalizedSortDir,
                normalizedSortBy == "createdat" ? last.CreatedAt : normalizedSortBy == "updatedat" ? last.UpdatedAt : null,
                normalizedSortBy == "number" ? last.Number : null,
                last.Id));
        }

        return Ok(new TaskListPageResponse(projected, nextCursor, hasMore, totalCount));
    }

    [HttpGet("{idOrKey}/activities")]
    [EndpointName("listTaskActivities")]
    [ProducesResponseType(typeof(TaskActivityPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskActivityPageResponse>> ListActivities(
        string idOrKey,
        [FromQuery] int? limit = null,
        [FromQuery] string? cursor = null,
        CancellationToken ct = default)
    {
        if (limit.HasValue && (limit.Value < 1 || limit.Value > CursorPagination.MaxActivityLimit))
        {
            return BadRequest(new ApiErrorResponse("invalid_limit", $"limit 必须在 1 到 {CursorPagination.MaxActivityLimit} 之间。"));
        }

        CursorPagination.ActivityCursorPayload? parsedCursor = null;
        if (!string.IsNullOrWhiteSpace(cursor) &&
            (!CursorPagination.TryDecode<CursorPagination.ActivityCursorPayload>(cursor, out parsedCursor) || parsedCursor is null))
        {
            return BadRequest(new ApiErrorResponse("invalid_cursor", "无效的动态流分页游标。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound(new ApiErrorResponse("task_not_found", $"未找到任务 '{idOrKey}'。"));
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Viewer, ct))
        {
            return Forbid();
        }

        var effectiveLimit = limit ?? CursorPagination.DefaultActivityLimit;
        var actQuery = db.TaskActivities
            .AsNoTracking()
            .Where(a => a.TaskId == task.Id);

        if (parsedCursor is not null)
        {
            var ts = parsedCursor.CreatedAt;
            var cid = parsedCursor.Id;
            actQuery = actQuery.Where(a => a.CreatedAt < ts || (a.CreatedAt == ts && a.Id.CompareTo(cid) < 0));
        }

        var rows = await actQuery
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(effectiveLimit + 1)
            .Select(a => new TaskActivityResponse(
                a.Id,
                a.ActorPrincipalId,
                a.ActorPrincipal!.DisplayName,
                a.ActorPrincipal.UserProfile != null ? a.ActorPrincipal.UserProfile.Kind : (PrincipalKind?)null,
                a.Action,
                a.Field,
                a.OldValue,
                a.NewValue,
                a.DetailMd,
                a.IsAgentSummary,
                a.CreatedAt,
                a.CoAuthorType,
                a.CoAuthorName))
            .ToListAsync(ct);

        var hasMore = rows.Count > effectiveLimit;
        if (hasMore)
        {
            rows = rows.Take(effectiveLimit).ToList();
        }

        var nextCursor = hasMore && rows.Count > 0
            ? CursorPagination.Encode(new CursorPagination.ActivityCursorPayload(rows[^1].CreatedAt, rows[^1].Id))
            : null;

        return Ok(new TaskActivityPageResponse(rows, nextCursor, hasMore));
    }

    [HttpGet("{idOrKey}")]
    [EndpointName("getTask")]
    [ProducesResponseType(typeof(TaskDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TaskDetailResponse>> GetByIdOrKey(string idOrKey, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Viewer, ct))
        {
            return Forbid();
        }

        return Ok(await BuildTaskDetailResponseAsync(task, current.PrincipalId, ct));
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
                        req.LabelIds), current.PrincipalId, innerCt);

                    var detail = await BuildTaskDetailResponseAsync(created, current.PrincipalId, innerCt);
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
        var task = await resolver.ResolveAsync(idOrKey, ct);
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
                var snapshot = await BuildTaskDetailResponseAsync(task, current.PrincipalId, ct);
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
            req.RemoveLabelIds), current.PrincipalId, ct);

        if (!ok || updated is null)
        {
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
        var task = await resolver.ResolveAsync(idOrKey, ct);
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
                var activity = new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = current.PrincipalId,
                    Action = "COMMENTED",
                    DetailMd = req.ContentMd.Trim(),
                    IsAgentSummary = req.IsAgentSummary || current.Kind == PrincipalKind.Agent
                };

                db.TaskActivities.Add(activity);
                task.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(innerCt);

                var response = new TaskCommentResponse(
                    activity.Id,
                    activity.TaskId,
                    activity.ActorPrincipalId,
                    current.DisplayName,
                    activity.Action,
                    activity.DetailMd,
                    activity.IsAgentSummary,
                    activity.CreatedAt,
                    activity.CoAuthorType,
                    activity.CoAuthorName);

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
        var task = await resolver.ResolveAsync(idOrKey, ct);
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
        var task = await resolver.ResolveAsync(idOrKey, ct);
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
        var task = await resolver.ResolveAsync(idOrKey, ct);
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

    private async Task<TaskDetailResponse> BuildTaskDetailResponseAsync(TaskItem task, Guid actorPrincipalId, CancellationToken ct)
    {
        var accessibleProjectIds = await accessService.GetAccessibleProjectIdsAsync(
            actorPrincipalId,
            AclRole.Viewer,
            workspaceId: null,
            ct);

        var aliases = await db.TaskKeyAliases
            .AsNoTracking()
            .Where(a => a.TaskId == task.Id)
            .Select(a => a.OldKey)
            .ToListAsync(ct);

        var children = await db.Tasks
            .AsNoTracking()
            .Where(c => c.ParentTaskId == task.Id)
            .OrderBy(c => c.SortOrder)
            .Select(c => new TaskChildSummaryResponse(
                c.Id,
                c.Number,
                c.ShortKey,
                c.ShortKey ?? $"#{c.Number}",
                c.Title,
                c.State!.Name,
                c.State.Category,
                c.State.Color,
                c.Priority))
            .ToListAsync(ct);

        var rawLinks = await db.TaskLinks
            .AsNoTracking()
            .Where(l => l.SourceTaskId == task.Id || l.TargetTaskId == task.Id)
            .Select(l => new
            {
                l.SourceTaskId,
                SourceProjectId = l.SourceTask!.ProjectId,
                SourceKey = l.SourceTask.ShortKey ?? $"#{l.SourceTask.Number}",
                SourceTitle = l.SourceTask.Title,
                SourceCategory = l.SourceTask.State!.Category,
                l.TargetTaskId,
                TargetProjectId = l.TargetTask!.ProjectId,
                TargetKey = l.TargetTask.ShortKey ?? $"#{l.TargetTask.Number}",
                TargetTitle = l.TargetTask.Title,
                TargetCategory = l.TargetTask.State!.Category,
                l.LinkType,
                l.LinkTypeDefinitionId,
                LinkTypeKey = l.LinkTypeDefinition!.Key,
                LinkTypeName = l.LinkTypeDefinition.Name,
                Semantics = l.LinkTypeDefinition.Semantics,
                OutwardLabel = l.LinkTypeDefinition.OutwardLabel,
                InwardLabel = l.LinkTypeDefinition.InwardLabel,
                Color = l.LinkTypeDefinition.Color,
                SortOrder = l.LinkTypeDefinition.SortOrder
            })
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.LinkTypeKey)
            .ToListAsync(ct);

        var links = rawLinks
            .Where(l =>
            {
                var counterpartProjectId = l.SourceTaskId == task.Id ? l.TargetProjectId : l.SourceProjectId;
                return accessibleProjectIds.Contains(counterpartProjectId);
            })
            .Select(l =>
            {
                var isSymmetric = l.Semantics == TaskLinkSemantics.Symmetric;
                var isOutward = l.SourceTaskId == task.Id;
                var direction = isSymmetric
                    ? TaskLinkDirection.Symmetric
                    : isOutward ? TaskLinkDirection.Outward : TaskLinkDirection.Inward;
                var perspectiveLabel = isSymmetric
                    ? l.OutwardLabel
                    : isOutward ? l.OutwardLabel : l.InwardLabel;
                var counterpartId = isOutward ? l.TargetTaskId : l.SourceTaskId;
                var counterpartKey = isOutward ? l.TargetKey : l.SourceKey;
                var counterpartTitle = isOutward ? l.TargetTitle : l.SourceTitle;
                var counterpartCategory = isOutward ? l.TargetCategory : l.SourceCategory;

                return new TaskLinkDetailResponse(
                    l.SourceTaskId,
                    l.SourceKey,
                    l.SourceTitle,
                    l.SourceCategory,
                    l.TargetTaskId,
                    l.TargetKey,
                    l.TargetTitle,
                    l.TargetCategory,
                    l.LinkType,
                    l.LinkTypeDefinitionId,
                    l.LinkTypeKey,
                    l.LinkTypeName,
                    l.Semantics,
                    l.OutwardLabel,
                    l.InwardLabel,
                    l.Color,
                    direction,
                    perspectiveLabel,
                    counterpartId,
                    counterpartKey,
                    counterpartTitle,
                    counterpartCategory);
            })
            .ToList();

        var rawActivities = await db.TaskActivities
            .AsNoTracking()
            .Where(a => a.TaskId == task.Id)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(CursorPagination.DefaultActivityLimit + 1)
            .Select(a => new TaskActivityResponse(
                a.Id,
                a.ActorPrincipalId,
                a.ActorPrincipal!.DisplayName,
                a.ActorPrincipal.UserProfile != null ? a.ActorPrincipal.UserProfile.Kind : (PrincipalKind?)null,
                a.Action,
                a.Field,
                a.OldValue,
                a.NewValue,
                a.DetailMd,
                a.IsAgentSummary,
                a.CreatedAt,
                a.CoAuthorType,
                a.CoAuthorName))
            .ToListAsync(ct);

        var activitiesHasMore = rawActivities.Count > CursorPagination.DefaultActivityLimit;
        var activities = activitiesHasMore
            ? rawActivities.Take(CursorPagination.DefaultActivityLimit).ToList()
            : rawActivities;
        var activitiesNextCursor = activitiesHasMore && activities.Count > 0
            ? CursorPagination.Encode(new CursorPagination.ActivityCursorPayload(activities[^1].CreatedAt, activities[^1].Id))
            : null;

        var cycleIds = await db.CycleTasks
            .AsNoTracking()
            .Where(ctItem => ctItem.TaskId == task.Id)
            .Select(ctItem => ctItem.CycleId)
            .ToListAsync(ct);

        var mountedProjectIds = await db.ProjectTasks
            .AsNoTracking()
            .Where(pt => pt.TaskId == task.Id)
            .Select(pt => pt.ProjectId)
            .ToListAsync(ct);

        // 与 List 投影保持一致：统计尚未关闭的源任务指向本任务的 Blocking 语义依赖
        var unresolvedBlockers = links.Count(l =>
            l.TargetTaskId == task.Id &&
            l.Semantics == TaskLinkSemantics.Blocking &&
            l.SourceCategory != StateCategory.Closed);
        var stateCategory = task.State?.Category;

        string? parentKey = null;
        string? parentTitle = null;
        if (task.ParentTaskId.HasValue)
        {
            var parentInfo = await db.Tasks
                .AsNoTracking()
                .Where(p => p.Id == task.ParentTaskId.Value)
                .Select(p => new { p.ProjectId, Key = p.ShortKey ?? "#" + p.Number, p.Title })
                .FirstOrDefaultAsync(ct);
            if (parentInfo is not null && accessibleProjectIds.Contains(parentInfo.ProjectId))
            {
                parentKey = parentInfo.Key;
                parentTitle = parentInfo.Title;
            }
        }

        var detailLabelsMap = await taskLabelsService.LoadBadgesForTasksAsync([task.Id], ct);
        var detailLabels = detailLabelsMap.GetValueOrDefault(task.Id, []);

        return new TaskDetailResponse(
            task.Id,
            task.Number,
            task.ShortKey ?? $"#{task.Number}",
            task.ProjectId,
            task.Project?.Name,
            task.Project?.KeyPrefix,
            task.Project?.IsImplicit ?? false,
            task.NamespaceProjectId,
            task.SeqNum,
            task.ShortKey,
            aliases,
            task.ParentTaskId,
            parentKey,
            parentTitle,
            task.StateId,
            task.State?.Name,
            stateCategory,
            task.State?.Color,
            task.Resolution,
            task.Title,
            task.DescriptionMd,
            task.Emoji,
            task.Priority,
            task.SortOrder,
            task.AssigneePrincipalId,
            task.AssigneePrincipal?.DisplayName,
            task.AssigneePrincipal?.UserProfile?.Kind,
            task.CreatorPrincipalId,
            children.Count,
            children.Count(c => c.StateCategory == StateCategory.Closed),
            unresolvedBlockers,
            stateCategory.HasValue && stateCategory.Value != StateCategory.Closed && unresolvedBlockers == 0,
            cycleIds,
            mountedProjectIds,
            children,
            links,
            activities,
            task.CreatedAt,
            task.UpdatedAt,
            task.ClosedAt,
            activitiesHasMore,
            activitiesNextCursor,
            detailLabels);
    }
}
