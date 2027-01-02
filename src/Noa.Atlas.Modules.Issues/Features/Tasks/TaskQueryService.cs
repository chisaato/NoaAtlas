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

public sealed record TaskListQuery(
    Guid ActorPrincipalId,
    Guid CurrentWorkspaceId,
    string? Jql = null,
    Guid? ProjectId = null,
    string? ProjectKey = null,
    bool IncludeSubtree = true,
    Guid? CycleId = null,
    StateCategory? Category = null,
    bool ReadyOnly = false,
    bool IncludeImplicit = true,
    string? SearchTerm = null,
    int? Limit = null,
    string? Cursor = null,
    string? SortBy = null,
    string? SortDir = null,
    bool? IncludeTotal = null,
    int? Page = null);

public sealed record TaskQueryResult<T>(
    T? Value = default,
    bool IsForbidden = false,
    bool IsNotFound = false,
    bool IsConflict = false,
    ApiErrorResponse? Error = null,
    JqlErrorResponse? JqlError = null)
{
    public bool Succeeded => !IsForbidden && !IsNotFound && !IsConflict && Error is null && JqlError is null;
}

public sealed class TaskQueryService(
    IssuesDbContext db,
    ProjectAccessService accessService,
    WorkspaceContextAccessor workspaceContext,
    TaskIdentifierResolver resolver,
    TaskLabelsService taskLabelsService,
    JqlCompiler jqlCompiler)
{
    public async Task<TaskQueryResult<TaskListPageResponse>> ListPageAsync(TaskListQuery req, CancellationToken ct = default)
    {
        if (req.Limit.HasValue && (req.Limit.Value < 1 || req.Limit.Value > CursorPagination.MaxTaskLimit))
        {
            return new TaskQueryResult<TaskListPageResponse>(
                Error: new ApiErrorResponse("invalid_limit", $"limit 必须在 1 到 {CursorPagination.MaxTaskLimit} 之间。"));
        }

        if (req.Page.HasValue && !string.IsNullOrWhiteSpace(req.Cursor))
        {
            return new TaskQueryResult<TaskListPageResponse>(
                Error: new ApiErrorResponse("invalid_pagination_mode", "page 与 cursor 分页参数不能同时传入。"));
        }

        if (req.Page.HasValue && req.Page.Value < 1)
        {
            return new TaskQueryResult<TaskListPageResponse>(
                Error: new ApiErrorResponse("invalid_page", "page 必须为大于或等于 1 的整数。"));
        }

        var effectiveLimit = req.Limit ?? CursorPagination.DefaultTaskLimit;
        var normalizedSortBy = (req.SortBy ?? "updatedAt").Trim().ToLowerInvariant();
        if (normalizedSortBy is not ("updatedat" or "createdat" or "number" or "priority" or "displaykey"))
        {
            return new TaskQueryResult<TaskListPageResponse>(
                Error: new ApiErrorResponse("invalid_sort_by", "sortBy 仅支持 updatedAt、createdAt、number、priority 或 displayKey。"));
        }

        var normalizedSortDir = (req.SortDir ?? "desc").Trim().ToLowerInvariant();
        if (normalizedSortDir is not ("desc" or "asc"))
        {
            return new TaskQueryResult<TaskListPageResponse>(
                Error: new ApiErrorResponse("invalid_sort_dir", "sortDir 仅支持 desc 或 asc。"));
        }

        CursorPagination.TaskCursorPayload? parsedCursor = null;
        if (!string.IsNullOrWhiteSpace(req.Cursor))
        {
            if (!CursorPagination.TryDecode<CursorPagination.TaskCursorPayload>(req.Cursor, out parsedCursor) ||
                parsedCursor is null ||
                !string.Equals(parsedCursor.SortBy, normalizedSortBy, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(parsedCursor.SortDir, normalizedSortDir, StringComparison.OrdinalIgnoreCase) ||
                ((normalizedSortBy is "updatedat" or "createdat") && !parsedCursor.Timestamp.HasValue) ||
                (normalizedSortBy == "number" && !parsedCursor.Number.HasValue) ||
                (normalizedSortBy == "priority" && !parsedCursor.Priority.HasValue) ||
                (normalizedSortBy == "displaykey" && (parsedCursor.DisplayKey is null || !parsedCursor.Number.HasValue)))
            {
                return new TaskQueryResult<TaskListPageResponse>(
                    Error: new ApiErrorResponse("invalid_cursor", "无效或与当前排序不匹配的分页游标。"));
            }
        }

        var accessibleIds = await accessService.GetAccessibleProjectIdsAsync(
            req.ActorPrincipalId, AclRole.Viewer, req.CurrentWorkspaceId, ct);

        var query = db.Tasks
            .AsNoTracking()
            .Where(t => accessibleIds.Contains(t.ProjectId) ||
                        t.ProjectLinks.Any(pl => accessibleIds.Contains(pl.ProjectId)));

        if (!string.IsNullOrWhiteSpace(req.Jql))
        {
            try
            {
                var expr = await jqlCompiler.CompileAsync(req.Jql, req.ActorPrincipalId, req.CurrentWorkspaceId, ct);
                query = query.Where(expr);
            }
            catch (JqlParseException ex)
            {
                return new TaskQueryResult<TaskListPageResponse>(
                    JqlError: new JqlErrorResponse(
                        "invalid_jql",
                        ex.Message,
                        ex.Line,
                        ex.Column,
                        JqlCompiler.SupportedFields));
            }
        }

        if (!req.IncludeImplicit && !req.ProjectId.HasValue && string.IsNullOrWhiteSpace(req.ProjectKey))
        {
            query = query.Where(t => !t.Project!.IsImplicit);
        }

        if (req.ProjectId.HasValue || !string.IsNullOrWhiteSpace(req.ProjectKey))
        {
            Guid? rootProjectId = req.ProjectId;
            if (!rootProjectId.HasValue && !string.IsNullOrWhiteSpace(req.ProjectKey))
            {
                var norm = req.ProjectKey.Trim().ToUpperInvariant();
                rootProjectId = await db.Projects
                    .AsNoTracking()
                    .Where(p => accessibleIds.Contains(p.Id) && p.KeyPrefix == norm)
                    .Select(p => (Guid?)p.Id)
                    .FirstOrDefaultAsync(ct);

                if (!rootProjectId.HasValue)
                {
                    return new TaskQueryResult<TaskListPageResponse>(
                        Value: new TaskListPageResponse([], null, false, req.IncludeTotal ?? (parsedCursor is null) ? 0 : null));
                }
            }

            if (rootProjectId.HasValue)
            {
                if (!accessibleIds.Contains(rootProjectId.Value))
                {
                    return new TaskQueryResult<TaskListPageResponse>(IsForbidden: true);
                }

                HashSet<Guid> targetSet;
                if (req.IncludeSubtree)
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

        if (req.CycleId.HasValue)
        {
            query = query.Where(t => t.CycleLinks.Any(cl => cl.CycleId == req.CycleId.Value));
        }

        if (req.Category.HasValue)
        {
            query = query.Where(t => t.State!.Category == req.Category.Value);
        }

        if (req.ReadyOnly)
        {
            query = query.Where(t =>
                t.State!.Category != StateCategory.Closed &&
                !db.TaskLinks.Any(l =>
                    l.TargetTaskId == t.Id &&
                    l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking &&
                    l.SourceTask!.State!.Category != StateCategory.Closed));
        }

        query = TaskSearchFilter.Apply(query, db, req.SearchTerm);

        var isPageMode = req.Page.HasValue;
        var shouldComputeTotal = isPageMode || (req.IncludeTotal ?? (parsedCursor is null));
        int? totalCount = shouldComputeTotal ? await query.CountAsync(ct) : null;
        int? totalPages = isPageMode && totalCount.HasValue
            ? (totalCount.Value == 0 ? 0 : (int)Math.Ceiling(totalCount.Value / (double)effectiveLimit))
            : null;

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
            else if (normalizedSortBy == "priority" && parsedCursor.Priority.HasValue)
            {
                var prioVal = (TaskPriority)parsedCursor.Priority.Value;
                query = normalizedSortDir == "desc"
                    ? query.Where(t => t.Priority < prioVal || (t.Priority == prioVal && t.Id.CompareTo(cursorId) < 0))
                    : query.Where(t => t.Priority > prioVal || (t.Priority == prioVal && t.Id.CompareTo(cursorId) > 0));
            }
            else if (normalizedSortBy == "displaykey" && parsedCursor.DisplayKey is not null && parsedCursor.Number.HasValue)
            {
                var keyVal = parsedCursor.DisplayKey;
                var numVal = parsedCursor.Number.Value;
                query = normalizedSortDir == "desc"
                    ? query.Where(t =>
                        string.Compare(t.ShortKey ?? "", keyVal) < 0 ||
                        ((t.ShortKey ?? "") == keyVal && (t.Number < numVal || (t.Number == numVal && t.Id.CompareTo(cursorId) < 0))))
                    : query.Where(t =>
                        string.Compare(t.ShortKey ?? "", keyVal) > 0 ||
                        ((t.ShortKey ?? "") == keyVal && (t.Number > numVal || (t.Number == numVal && t.Id.CompareTo(cursorId) > 0))));
            }
        }

        IOrderedQueryable<TaskItem> orderedQuery = (normalizedSortBy, normalizedSortDir) switch
        {
            ("updatedat", "asc") => query.OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id),
            ("createdat", "desc") => query.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id),
            ("createdat", "asc") => query.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id),
            ("number", "desc") => query.OrderByDescending(t => t.Number).ThenByDescending(t => t.Id),
            ("number", "asc") => query.OrderBy(t => t.Number).ThenBy(t => t.Id),
            ("priority", "desc") => query.OrderByDescending(t => t.Priority).ThenByDescending(t => t.Id),
            ("priority", "asc") => query.OrderBy(t => t.Priority).ThenBy(t => t.Id),
            ("displaykey", "desc") => query.OrderByDescending(t => t.ShortKey ?? "").ThenByDescending(t => t.Number).ThenByDescending(t => t.Id),
            ("displaykey", "asc") => query.OrderBy(t => t.ShortKey ?? "").ThenBy(t => t.Number).ThenBy(t => t.Id),
            _ => query.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Id)
        };

        List<TaskListRowProjection> items;
        bool hasMore;

        if (isPageMode)
        {
            // Deferred Join（两段延迟关联查询）：使用 long 计算 offset 避免大页码 32 位溢出
            var offset = (long)(req.Page!.Value - 1) * effectiveLimit;
            if ((totalCount.HasValue && offset >= totalCount.Value) || offset > int.MaxValue)
            {
                return new TaskQueryResult<TaskListPageResponse>(
                    Value: new TaskListPageResponse([], null, false, totalCount, req.Page.Value, effectiveLimit, totalPages));
            }

            var orderedPageIds = await orderedQuery
                .Select(t => t.Id)
                .Skip((int)offset)
                .Take(effectiveLimit)
                .ToListAsync(ct);

            hasMore = totalPages.HasValue && req.Page.Value < totalPages.Value;
            if (orderedPageIds.Count == 0)
            {
                return new TaskQueryResult<TaskListPageResponse>(
                    Value: new TaskListPageResponse([], null, false, totalCount, req.Page.Value, effectiveLimit, totalPages));
            }

            var hydrated = await ProjectTaskRowsAsync(
                db.Tasks.AsNoTracking().Where(t => orderedPageIds.Contains(t.Id)),
                ct);
            var byId = hydrated.ToDictionary(x => x.Id);
            items = new List<TaskListRowProjection>(orderedPageIds.Count);
            foreach (var id in orderedPageIds)
            {
                if (byId.TryGetValue(id, out var row))
                {
                    items.Add(row);
                }
            }
        }
        else
        {
            items = await ProjectTaskRowsAsync(orderedQuery.Take(effectiveLimit + 1), ct);
            hasMore = items.Count > effectiveLimit;
            if (hasMore)
            {
                items = items.Take(effectiveLimit).ToList();
            }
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

        // 单次批量投影当前页涉及的父任务信息（零 N+1，且受 ACL 可访问项目集约束）
        var parentIds = items.Where(i => i.ParentTaskId.HasValue).Select(i => i.ParentTaskId!.Value).Distinct().ToList();
        var parentsById = parentIds.Count == 0
            ? new Dictionary<Guid, (string DisplayKey, string Title)>()
            : (await db.Tasks
                .AsNoTracking()
                .Where(p => parentIds.Contains(p.Id))
                .Select(p => new { p.Id, p.ProjectId, p.ShortKey, p.Number, p.Title })
                .ToListAsync(ct))
                .Where(p => accessibleIds.Contains(p.ProjectId))
                .ToDictionary(p => p.Id, p => (DisplayKey: p.ShortKey ?? $"#{p.Number}", p.Title));

        var projected = items
            .Select(i =>
            {
                var blockers = blockedTaskIds.GetValueOrDefault(i.Id, 0);
                (string DisplayKey, string Title) parentInfo = default;
                var hasParent = i.ParentTaskId.HasValue && parentsById.TryGetValue(i.ParentTaskId.Value, out parentInfo);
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
                    labelsByTask.GetValueOrDefault(i.Id, []),
                    TaskMetadataHelper.ToDictionary(i.MetadataJson),
                    hasParent ? parentInfo.DisplayKey : null,
                    hasParent ? parentInfo.Title : null);
            })
            .ToList();

        string? nextCursor = null;
        if (!isPageMode && hasMore && projected.Count > 0)
        {
            var last = projected[^1];
            nextCursor = CursorPagination.Encode(new CursorPagination.TaskCursorPayload(
                normalizedSortBy,
                normalizedSortDir,
                normalizedSortBy == "createdat" ? last.CreatedAt : normalizedSortBy == "updatedat" ? last.UpdatedAt : null,
                normalizedSortBy is "number" or "displaykey" ? last.Number : null,
                last.Id,
                normalizedSortBy == "priority" ? (int)last.Priority : null,
                normalizedSortBy == "displaykey" ? (last.ShortKey ?? "") : null));
        }

        return new TaskQueryResult<TaskListPageResponse>(
            Value: new TaskListPageResponse(
                projected,
                nextCursor,
                hasMore,
                totalCount,
                isPageMode ? req.Page!.Value : null,
                isPageMode ? effectiveLimit : null,
                totalPages));
    }

    private static Task<List<TaskListRowProjection>> ProjectTaskRowsAsync(
        IQueryable<TaskItem> source,
        CancellationToken ct) =>
        source
            .Select(t => new TaskListRowProjection(
                t.Id,
                t.Number,
                t.ProjectId,
                t.Project!.Name,
                t.Project.KeyPrefix,
                t.Project.IsImplicit,
                t.NamespaceProjectId,
                t.SeqNum,
                t.ShortKey,
                t.ParentTaskId,
                t.ParentTask != null ? (Guid?)t.ParentTask.ProjectId : null,
                t.ParentTask != null ? t.ParentTask.ShortKey : null,
                t.ParentTask != null ? (long?)t.ParentTask.Number : null,
                t.StateId,
                t.State!.Name,
                t.State.Category,
                t.State.Color,
                t.Resolution,
                t.Title,
                t.DescriptionMd,
                t.Emoji,
                t.Priority,
                t.SortOrder,
                t.AssigneePrincipalId,
                t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null,
                t.AssigneePrincipal != null && t.AssigneePrincipal.UserProfile != null
                    ? t.AssigneePrincipal.UserProfile.Kind
                    : (PrincipalKind?)null,
                t.CreatorPrincipalId,
                t.ChildTasks.Count,
                t.ChildTasks.Count(c => c.State!.Category == StateCategory.Closed),
                t.CycleLinks.Select(cl => cl.CycleId).ToList(),
                t.ProjectLinks.Select(pl => pl.ProjectId).ToList(),
                t.CreatedAt,
                t.UpdatedAt,
                t.ClosedAt,
                t.MetadataJson))
            .ToListAsync(ct);

    public async Task<TaskQueryResult<TaskActivityPageResponse>> ListActivitiesAsync(
        string idOrKey,
        Guid actorPrincipalId,
        int? limit = null,
        string? cursor = null,
        CancellationToken ct = default)
    {
        if (limit.HasValue && (limit.Value < 1 || limit.Value > CursorPagination.MaxActivityLimit))
        {
            return new TaskQueryResult<TaskActivityPageResponse>(
                Error: new ApiErrorResponse("invalid_limit", $"limit 必须在 1 到 {CursorPagination.MaxActivityLimit} 之间。"));
        }

        CursorPagination.ActivityCursorPayload? parsedCursor = null;
        if (!string.IsNullOrWhiteSpace(cursor) &&
            (!CursorPagination.TryDecode<CursorPagination.ActivityCursorPayload>(cursor, out parsedCursor) || parsedCursor is null))
        {
            return new TaskQueryResult<TaskActivityPageResponse>(
                Error: new ApiErrorResponse("invalid_cursor", "无效的动态流分页游标。"));
        }

        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(actorPrincipalId, ct);
        var resolved = await resolver.ResolveForPrincipalAsync(
            idOrKey, wsResult.Workspace?.Id, actorPrincipalId, accessService, ct);
        if (resolved.IsAmbiguous)
        {
            return new TaskQueryResult<TaskActivityPageResponse>(
                IsConflict: true,
                Error: new ApiErrorResponse("ambiguous_short_key", $"短 ID '{idOrKey}' 在多个可访问工作空间中均存在匹配，请指定工作空间或使用全局数字 ID。"));
        }
        var task = resolved.Task;
        if (task is null)
        {
            return new TaskQueryResult<TaskActivityPageResponse>(
                IsNotFound: true,
                Error: new ApiErrorResponse("task_not_found", $"未找到任务 '{idOrKey}'。"));
        }

        if (!await accessService.HasTaskAccessAsync(actorPrincipalId, task, AclRole.Viewer, ct))
        {
            return new TaskQueryResult<TaskActivityPageResponse>(IsForbidden: true);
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

        var rows = (await actQuery
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(effectiveLimit + 1)
            .Select(a => new
            {
                a.Id, a.ActorPrincipalId, ActorName = a.ActorPrincipal!.DisplayName,
                ActorKind = a.ActorPrincipal.UserProfile != null ? a.ActorPrincipal.UserProfile.Kind : (PrincipalKind?)null,
                a.Action, a.Field, a.OldValue, a.NewValue, a.DetailMd, a.IsAgentSummary, a.CreatedAt, a.MetadataJson
            })
            .ToListAsync(ct))
            .Select(a => TaskMetadataHelper.ToActivityResponse(
                a.Id, a.ActorPrincipalId, a.ActorName, a.ActorKind, a.Action, a.Field, a.OldValue, a.NewValue, a.DetailMd, a.IsAgentSummary, a.CreatedAt, a.MetadataJson))
            .ToList();

        var hasMore = rows.Count > effectiveLimit;
        if (hasMore)
        {
            rows = rows.Take(effectiveLimit).ToList();
        }

        var nextCursor = hasMore && rows.Count > 0
            ? CursorPagination.Encode(new CursorPagination.ActivityCursorPayload(rows[^1].CreatedAt, rows[^1].Id))
            : null;

        return new TaskQueryResult<TaskActivityPageResponse>(
            Value: new TaskActivityPageResponse(rows, nextCursor, hasMore));
    }

    public async Task<TaskQueryResult<TaskDetailResponse>> GetDetailAsync(
        string idOrKey,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(actorPrincipalId, ct);
        var resolved = await resolver.ResolveForPrincipalAsync(
            idOrKey, wsResult.Workspace?.Id, actorPrincipalId, accessService, ct);
        if (resolved.IsAmbiguous)
        {
            return new TaskQueryResult<TaskDetailResponse>(
                IsConflict: true,
                Error: new ApiErrorResponse("ambiguous_short_key", $"短 ID '{idOrKey}' 在多个可访问工作空间中均存在匹配，请指定工作空间或使用全局数字 ID。"));
        }
        var task = resolved.Task;
        if (task is null)
        {
            return new TaskQueryResult<TaskDetailResponse>(IsNotFound: true);
        }

        if (!await accessService.HasTaskAccessAsync(actorPrincipalId, task, AclRole.Viewer, ct))
        {
            return new TaskQueryResult<TaskDetailResponse>(IsForbidden: true);
        }

        var detail = await BuildDetailResponseAsync(task, actorPrincipalId, ct);
        return new TaskQueryResult<TaskDetailResponse>(Value: detail);
    }

    public async Task<TaskDetailResponse> BuildDetailResponseAsync(TaskItem task, Guid actorPrincipalId, CancellationToken ct)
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
            .Where(c => c.ParentTaskId == task.Id &&
                        (accessibleProjectIds.Contains(c.ProjectId) ||
                         c.ProjectLinks.Any(pl => accessibleProjectIds.Contains(pl.ProjectId))))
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

        var counterpartTaskIds = rawLinks
            .Select(l => l.SourceTaskId == task.Id ? l.TargetTaskId : l.SourceTaskId)
            .Distinct()
            .ToList();
        var counterpartMountedByTask = counterpartTaskIds.Count == 0
            ? new Dictionary<Guid, List<Guid>>()
            : (await db.ProjectTasks
                .AsNoTracking()
                .Where(pt => counterpartTaskIds.Contains(pt.TaskId))
                .Select(pt => new { pt.TaskId, pt.ProjectId })
                .ToListAsync(ct))
                .GroupBy(pt => pt.TaskId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.ProjectId).ToList());

        var links = rawLinks
            .Where(l =>
            {
                var counterpartId = l.SourceTaskId == task.Id ? l.TargetTaskId : l.SourceTaskId;
                var counterpartProjectId = l.SourceTaskId == task.Id ? l.TargetProjectId : l.SourceProjectId;
                return accessibleProjectIds.Contains(counterpartProjectId) ||
                       (counterpartMountedByTask.TryGetValue(counterpartId, out var mounted) &&
                        mounted.Any(accessibleProjectIds.Contains));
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

        var rawActivities = (await db.TaskActivities
            .AsNoTracking()
            .Where(a => a.TaskId == task.Id)
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(CursorPagination.DefaultActivityLimit + 1)
            .Select(a => new
            {
                a.Id, a.ActorPrincipalId, ActorName = a.ActorPrincipal!.DisplayName,
                ActorKind = a.ActorPrincipal.UserProfile != null ? a.ActorPrincipal.UserProfile.Kind : (PrincipalKind?)null,
                a.Action, a.Field, a.OldValue, a.NewValue, a.DetailMd, a.IsAgentSummary, a.CreatedAt, a.MetadataJson
            })
            .ToListAsync(ct))
            .Select(a => TaskMetadataHelper.ToActivityResponse(
                a.Id, a.ActorPrincipalId, a.ActorName, a.ActorKind, a.Action, a.Field, a.OldValue, a.NewValue, a.DetailMd, a.IsAgentSummary, a.CreatedAt, a.MetadataJson))
            .ToList();

        var activitiesHasMore = rawActivities.Count > CursorPagination.DefaultActivityLimit;
        var activities = activitiesHasMore
            ? rawActivities.Take(CursorPagination.DefaultActivityLimit).ToList()
            : rawActivities;
        var activitiesNextCursor = activitiesHasMore && activities.Count > 0
            ? CursorPagination.Encode(new CursorPagination.ActivityCursorPayload(activities[^1].CreatedAt, activities[^1].Id))
            : null;

        var cycleIds = await db.CycleTasks
            .AsNoTracking()
            .Where(ctItem => ctItem.TaskId == task.Id && ctItem.Cycle!.WorkspaceId == task.WorkspaceId)
            .Select(ctItem => ctItem.CycleId)
            .ToListAsync(ct);

        var mountedProjectIds = await db.ProjectTasks
            .AsNoTracking()
            .Where(pt => pt.TaskId == task.Id && accessibleProjectIds.Contains(pt.ProjectId))
            .Select(pt => pt.ProjectId)
            .ToListAsync(ct);

        // 与 List 投影保持一致：统计尚未关闭的源任务指向本任务的 Blocking 语义依赖
        var unresolvedBlockers = links.Count(l =>
            l.TargetTaskId == task.Id &&
            l.Semantics == TaskLinkSemantics.Blocking &&
            l.SourceCategory != StateCategory.Closed);
        var stateCategory = task.State?.Category;

        Guid? visibleParentTaskId = null;
        string? parentKey = null;
        string? parentTitle = null;
        if (task.ParentTaskId.HasValue)
        {
            var parentInfo = await db.Tasks
                .AsNoTracking()
                .Where(p => p.Id == task.ParentTaskId.Value)
                .Select(p => new { p.ProjectId, Key = p.ShortKey ?? "#" + p.Number, p.Title })
                .FirstOrDefaultAsync(ct);
            if (parentInfo is not null)
            {
                var parentVisible = accessibleProjectIds.Contains(parentInfo.ProjectId) ||
                    await db.ProjectTasks.AsNoTracking()
                        .AnyAsync(pt => pt.TaskId == task.ParentTaskId.Value && accessibleProjectIds.Contains(pt.ProjectId), ct);
                if (parentVisible)
                {
                    visibleParentTaskId = task.ParentTaskId;
                    parentKey = parentInfo.Key;
                    parentTitle = parentInfo.Title;
                }
            }
        }

        var detailLabelsMap = await taskLabelsService.LoadBadgesForTasksAsync([task.Id], ct);
        var detailLabels = detailLabelsMap.GetValueOrDefault(task.Id, []);

        return new TaskDetailResponse(
            task.Id, task.WorkspaceId, task.Number, task.ShortKey ?? $"#{task.Number}",
            task.ProjectId, task.Project?.Name, task.Project?.KeyPrefix, task.Project?.IsImplicit ?? false,
            task.NamespaceProjectId, task.SeqNum, task.ShortKey, aliases,
            visibleParentTaskId, parentKey, parentTitle,
            task.StateId, task.State?.Name, stateCategory, task.State?.Color, task.Resolution,
            task.Title, task.DescriptionMd, task.Emoji, task.Priority, task.SortOrder,
            task.AssigneePrincipalId, task.AssigneePrincipal?.DisplayName, task.AssigneePrincipal?.UserProfile?.Kind,
            task.CreatorPrincipalId, children.Count, children.Count(c => c.StateCategory == StateCategory.Closed),
            unresolvedBlockers,
            stateCategory.HasValue && stateCategory.Value != StateCategory.Closed && unresolvedBlockers == 0,
            cycleIds, mountedProjectIds, children, links, activities,
            task.CreatedAt, task.UpdatedAt, task.ClosedAt,
            activitiesHasMore, activitiesNextCursor, detailLabels,
            TaskMetadataHelper.ToDictionary(task.MetadataJson));
    }
}
