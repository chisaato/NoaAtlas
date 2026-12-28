using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Labels;
using Noa.Atlas.Modules.Issues.Features.Workflows;

namespace Noa.Atlas.Modules.Issues.Features.Projects;

public sealed record WorkflowStateMigrationPreviewItem(
    Guid OldStateId,
    string OldStateName,
    StateCategory OldCategory,
    string OldColor,
    int TaskCount,
    Guid SuggestedTargetStateId);

public sealed record ProjectWorkflowMigrationPreviewResponse(
    Guid ProjectId,
    Guid CurrentWorkflowId,
    string CurrentWorkflowName,
    Guid TargetWorkflowId,
    string TargetWorkflowName,
    IReadOnlyList<Guid> AffectedProjectIds,
    int TotalAffectedTasks,
    IReadOnlyList<WorkflowStateMigrationPreviewItem> Items,
    IReadOnlyList<WorkflowStateResponse> TargetStates);

public sealed record ApplyProjectWorkflowRequest(
    Guid? TargetWorkflowId = null,
    Dictionary<Guid, Guid>? StateMappings = null);

public sealed record LabelMigrationPreviewItem(
    Guid OldLabelId,
    string OldLabelName,
    string OldColor,
    string? OldGroupKey,
    int TaskCount,
    Guid? SuggestedTargetLabelId);

public sealed record ProjectLabelSetMigrationPreviewResponse(
    Guid ProjectId,
    Guid? CurrentLabelSetId,
    string? CurrentLabelSetName,
    Guid TargetLabelSetId,
    string TargetLabelSetName,
    IReadOnlyList<Guid> AffectedProjectIds,
    int TotalAffectedTasks,
    IReadOnlyList<LabelMigrationPreviewItem> Items,
    IReadOnlyList<TaskLabelResponse> TargetLabels);

public sealed record ApplyProjectLabelSetRequest(
    Guid? TargetLabelSetId = null,
    Dictionary<Guid, Guid?>? LabelMappings = null);

public sealed record ProjectMigrationResult<T>(
    int StatusCode,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public bool Succeeded => ErrorCode is null;
    public static ProjectMigrationResult<T> Ok(T value) => new(StatusCodes.Status200OK, value);
    public static ProjectMigrationResult<T> Fail(int statusCode, string code, string message) => new(statusCode, default, code, message);
}

public sealed class ProjectTemplateMigrationService(
    IssuesDbContext db,
    WorkflowService workflowService,
    LabelSetService labelSetService,
    TimeProvider timeProvider)
{
    public async Task<bool> HasWorkflowMigrationImpactAsync(
        Guid projectId,
        Guid? targetWorkflowId,
        CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return false;
        }

        var targetWf = await ResolveTargetWorkflowAsync(project, targetWorkflowId, ct);
        if (targetWf is null)
        {
            return false;
        }

        var affectedProjectIds = await CollectInheritedSubtreeIdsAsync(project.Id, forWorkflow: true, ct);
        var targetStateIds = targetWf.States.Select(s => s.Id).ToHashSet();

        return await db.Tasks
            .AsNoTracking()
            .AnyAsync(t => affectedProjectIds.Contains(t.ProjectId) && !targetStateIds.Contains(t.StateId), ct);
    }

    public async Task<ProjectMigrationResult<ProjectWorkflowMigrationPreviewResponse>> PreviewWorkflowMigrationAsync(
        Guid projectId,
        Guid? targetWorkflowId,
        CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return ProjectMigrationResult<ProjectWorkflowMigrationPreviewResponse>.Fail(
                StatusCodes.Status404NotFound, "project_not_found", "未找到指定的项目。");
        }

        var currentWf = await workflowService.ResolveProjectWorkflowAsync(project.Id, ct);
        var targetWf = await ResolveTargetWorkflowAsync(project, targetWorkflowId, ct);
        if (targetWf is null)
        {
            return ProjectMigrationResult<ProjectWorkflowMigrationPreviewResponse>.Fail(
                StatusCodes.Status404NotFound, "workflow_not_found", "未找到目标工作流模板。");
        }

        var affectedProjectIds = await CollectInheritedSubtreeIdsAsync(project.Id, forWorkflow: true, ct);
        var targetStateIds = targetWf.States.Select(s => s.Id).ToHashSet();

        var grouped = await db.Tasks
            .AsNoTracking()
            .Where(t => affectedProjectIds.Contains(t.ProjectId) && !targetStateIds.Contains(t.StateId))
            .GroupBy(t => new { t.StateId, t.State!.Name, t.State.Category, t.State.Color, t.State.SortOrder })
            .Select(g => new
            {
                g.Key.StateId,
                g.Key.Name,
                g.Key.Category,
                g.Key.Color,
                g.Key.SortOrder,
                Count = g.Count()
            })
            .OrderBy(x => x.SortOrder)
            .ToListAsync(ct);

        var targetStatesOrdered = targetWf.States.OrderBy(s => s.SortOrder).ToList();
        var items = grouped
            .Select(g => new WorkflowStateMigrationPreviewItem(
                g.StateId,
                g.Name,
                g.Category,
                g.Color,
                g.Count,
                SuggestTargetStateId(g.Name, g.Category, targetStatesOrdered)))
            .ToList();

        var targetStateDtos = targetStatesOrdered
            .Select(s => new WorkflowStateResponse(s.Id, s.Name, s.Category, s.Color, s.SortOrder, s.IsDefault))
            .ToList();

        return ProjectMigrationResult<ProjectWorkflowMigrationPreviewResponse>.Ok(
            new ProjectWorkflowMigrationPreviewResponse(
                project.Id,
                currentWf.Id,
                currentWf.Name,
                targetWf.Id,
                targetWf.Name,
                affectedProjectIds,
                items.Sum(i => i.TaskCount),
                items,
                targetStateDtos));
    }

    public async Task<ProjectMigrationResult<bool>> ApplyWorkflowAsync(
        Guid projectId,
        ApplyProjectWorkflowRequest req,
        CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return ProjectMigrationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "project_not_found", "未找到指定的项目。");
        }

        var targetWf = await ResolveTargetWorkflowAsync(project, req.TargetWorkflowId, ct);
        if (targetWf is null)
        {
            return ProjectMigrationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "workflow_not_found", "未找到目标工作流模板。");
        }

        var affectedProjectIds = await CollectInheritedSubtreeIdsAsync(project.Id, forWorkflow: true, ct);
        var targetStatesById = targetWf.States.ToDictionary(s => s.Id);
        var targetStateIds = targetStatesById.Keys.ToHashSet();

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var tasksToMigrate = await db.Tasks
            .Where(t => affectedProjectIds.Contains(t.ProjectId) && !targetStateIds.Contains(t.StateId))
            .ToListAsync(ct);

        if (tasksToMigrate.Count > 0)
        {
            var mappings = req.StateMappings ?? [];
            var requiredOldStateIds = tasksToMigrate.Select(t => t.StateId).Distinct().ToList();
            foreach (var oldStateId in requiredOldStateIds)
            {
                if (!mappings.TryGetValue(oldStateId, out var targetStateId) || !targetStatesById.ContainsKey(targetStateId))
                {
                    await tx.RollbackAsync(ct);
                    return ProjectMigrationResult<bool>.Fail(
                        StatusCodes.Status400BadRequest,
                        "incomplete_state_mappings",
                        $"缺少旧状态 '{oldStateId}' 的合法目标状态映射。");
                }
            }

            var now = timeProvider.GetUtcNow();
            foreach (var task in tasksToMigrate)
            {
                var nextStateId = mappings[task.StateId];
                var nextState = targetStatesById[nextStateId];
                task.StateId = nextStateId;
                task.UpdatedAt = now;
                if (nextState.Category == StateCategory.Closed)
                {
                    task.ClosedAt ??= now;
                    if (task.Resolution == TaskResolution.None)
                    {
                        task.Resolution = TaskResolution.Completed;
                    }
                }
                else
                {
                    task.ClosedAt = null;
                }
            }
        }

        project.WorkflowId = req.TargetWorkflowId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ProjectMigrationResult<bool>.Ok(true);
    }

    public async Task<ProjectMigrationResult<ProjectLabelSetMigrationPreviewResponse>> PreviewLabelSetMigrationAsync(
        Guid projectId,
        Guid? targetLabelSetId,
        CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return ProjectMigrationResult<ProjectLabelSetMigrationPreviewResponse>.Fail(
                StatusCodes.Status404NotFound, "project_not_found", "未找到指定的项目。");
        }

        var currentSet = await labelSetService.ResolveProjectLabelSetAsync(project.Id, ct);
        var targetSet = await ResolveTargetLabelSetAsync(project, targetLabelSetId, ct);
        if (targetSet is null)
        {
            return ProjectMigrationResult<ProjectLabelSetMigrationPreviewResponse>.Fail(
                StatusCodes.Status404NotFound, "label_set_not_found", "未找到目标标签集模板。");
        }

        var affectedProjectIds = await CollectInheritedSubtreeIdsAsync(project.Id, forWorkflow: false, ct);

        var grouped = await db.TaskItemLabels
            .AsNoTracking()
            .Where(tl => affectedProjectIds.Contains(tl.TaskItem!.ProjectId) && tl.Label!.LabelSetId != targetSet.Id)
            .GroupBy(tl => new { tl.LabelId, tl.Label!.Name, tl.Label.Color, tl.Label.GroupKey, tl.Label.SortOrder })
            .Select(g => new
            {
                g.Key.LabelId,
                g.Key.Name,
                g.Key.Color,
                g.Key.GroupKey,
                g.Key.SortOrder,
                Count = g.Select(x => x.TaskItemId).Distinct().Count()
            })
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        var totalAffectedTasks = await db.TaskItemLabels
            .AsNoTracking()
            .Where(tl => affectedProjectIds.Contains(tl.TaskItem!.ProjectId) && tl.Label!.LabelSetId != targetSet.Id)
            .Select(tl => tl.TaskItemId)
            .Distinct()
            .CountAsync(ct);

        var targetByName = targetSet.Labels
            .ToDictionary(l => l.Name, l => l.Id, StringComparer.OrdinalIgnoreCase);

        var items = grouped
            .Select(g => new LabelMigrationPreviewItem(
                g.LabelId,
                g.Name,
                g.Color,
                g.GroupKey,
                g.Count,
                targetByName.TryGetValue(g.Name, out var suggestedId) ? suggestedId : null))
            .ToList();

        var targetLabelDtos = targetSet.Labels
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Name, StringComparer.Ordinal)
            .Select(l => TaskLabelsService.ToResponse(l, targetSet.Name))
            .ToList();

        return ProjectMigrationResult<ProjectLabelSetMigrationPreviewResponse>.Ok(
            new ProjectLabelSetMigrationPreviewResponse(
                project.Id,
                currentSet?.Id,
                currentSet?.Name,
                targetSet.Id,
                targetSet.Name,
                affectedProjectIds,
                totalAffectedTasks,
                items,
                targetLabelDtos));
    }

    public async Task<ProjectMigrationResult<bool>> ApplyLabelSetAsync(
        Guid projectId,
        ApplyProjectLabelSetRequest req,
        CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null)
        {
            return ProjectMigrationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "project_not_found", "未找到指定的项目。");
        }

        var targetSet = await ResolveTargetLabelSetAsync(project, req.TargetLabelSetId, ct);
        if (targetSet is null)
        {
            return ProjectMigrationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "label_set_not_found", "未找到目标标签集模板。");
        }

        var targetLabelsById = targetSet.Labels.ToDictionary(l => l.Id);
        var mappings = req.LabelMappings ?? [];

        foreach (var (_, targetLabelId) in mappings)
        {
            if (targetLabelId.HasValue && !targetLabelsById.ContainsKey(targetLabelId.Value))
            {
                return ProjectMigrationResult<bool>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_label_mapping",
                    $"目标标签 '{targetLabelId.Value}' 不属于目标标签集「{targetSet.Name}」。");
            }
        }

        var affectedProjectIds = await CollectInheritedSubtreeIdsAsync(project.Id, forWorkflow: false, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var allAffectedLinks = await db.TaskItemLabels
            .Include(tl => tl.Label)
            .Where(tl => affectedProjectIds.Contains(tl.TaskItem!.ProjectId))
            .ToListAsync(ct);

        var now = timeProvider.GetUtcNow();
        foreach (var group in allAffectedLinks.GroupBy(tl => tl.TaskItemId))
        {
            var staleLinks = group.Where(tl => tl.Label is not null && tl.Label.LabelSetId != targetSet.Id).ToList();
            if (staleLinks.Count == 0)
            {
                continue;
            }

            var keptLabels = group
                .Where(tl => tl.Label is not null && tl.Label.LabelSetId == targetSet.Id)
                .Select(tl => tl.Label!)
                .ToList();

            var keptIds = keptLabels.Select(l => l.Id).ToHashSet();
            var usedExclusiveGroups = keptLabels
                .Where(l => !string.IsNullOrWhiteSpace(l.GroupKey))
                .Select(l => l.GroupKey!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var stale in staleLinks)
            {
                db.TaskItemLabels.Remove(stale);

                if (mappings.TryGetValue(stale.LabelId, out var mappedTargetId) &&
                    mappedTargetId.HasValue &&
                    targetLabelsById.TryGetValue(mappedTargetId.Value, out var targetLabel))
                {
                    if (keptIds.Contains(targetLabel.Id))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(targetLabel.GroupKey) &&
                        !usedExclusiveGroups.Add(targetLabel.GroupKey))
                    {
                        // 遵守目标标签集的互斥组约束：同一互斥组只保留一个标签
                        continue;
                    }

                    keptIds.Add(targetLabel.Id);
                    db.TaskItemLabels.Add(new TaskItemLabel
                    {
                        TaskItemId = group.Key,
                        LabelId = targetLabel.Id,
                        CreatedAt = now
                    });
                }
            }
        }

        project.LabelSetId = req.TargetLabelSetId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ProjectMigrationResult<bool>.Ok(true);
    }

    private async Task<List<Guid>> CollectInheritedSubtreeIdsAsync(Guid rootProjectId, bool forWorkflow, CancellationToken ct)
    {
        var all = await db.Projects
            .AsNoTracking()
            .Select(p => new { p.Id, p.ParentId, p.WorkflowId, p.LabelSetId })
            .ToListAsync(ct);

        var childrenByParent = all
            .Where(p => p.ParentId.HasValue)
            .GroupBy(p => p.ParentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<Guid> { rootProjectId };
        var queue = new Queue<Guid>();
        queue.Enqueue(rootProjectId);
        var visited = new HashSet<Guid> { rootProjectId };

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (!childrenByParent.TryGetValue(cur, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                var inherits = forWorkflow ? child.WorkflowId is null : child.LabelSetId is null;
                if (inherits && visited.Add(child.Id))
                {
                    result.Add(child.Id);
                    queue.Enqueue(child.Id);
                }
            }
        }

        return result;
    }

    private async Task<Workflow?> ResolveTargetWorkflowAsync(Project project, Guid? targetWorkflowId, CancellationToken ct)
    {
        if (targetWorkflowId.HasValue)
        {
            return await db.Workflows
                .AsNoTracking()
                .Include(w => w.States.OrderBy(s => s.SortOrder))
                .Include(w => w.Transitions)
                .FirstOrDefaultAsync(
                    w => w.Id == targetWorkflowId.Value && (w.WorkspaceId == null || w.WorkspaceId == project.WorkspaceId),
                    ct);
        }

        if (project.ParentId.HasValue)
        {
            return await workflowService.ResolveProjectWorkflowAsync(project.ParentId.Value, ct);
        }

        if (!project.IsImplicit)
        {
            var wsDefaultId = await db.Workspaces
                .AsNoTracking()
                .Where(w => w.Id == project.WorkspaceId)
                .Select(w => w.DefaultWorkflowId)
                .FirstOrDefaultAsync(ct);

            if (wsDefaultId.HasValue)
            {
                var wsWf = await db.Workflows
                    .AsNoTracking()
                    .Include(w => w.States.OrderBy(s => s.SortOrder))
                    .Include(w => w.Transitions)
                    .FirstOrDefaultAsync(w => w.Id == wsDefaultId.Value, ct);
                if (wsWf is not null)
                {
                    return wsWf;
                }
            }
        }

        var fallbackKey = project.IsImplicit ? "todo" : "simple";
        return await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .FirstOrDefaultAsync(w => w.WorkspaceId == null && w.Key == fallbackKey, ct);
    }

    private async Task<LabelSet?> ResolveTargetLabelSetAsync(Project project, Guid? targetLabelSetId, CancellationToken ct)
    {
        if (targetLabelSetId.HasValue)
        {
            return await db.LabelSets
                .AsNoTracking()
                .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
                .FirstOrDefaultAsync(ls => ls.Id == targetLabelSetId.Value && ls.WorkspaceId == project.WorkspaceId, ct);
        }

        if (project.ParentId.HasValue)
        {
            return await labelSetService.ResolveProjectLabelSetAsync(project.ParentId.Value, ct);
        }

        return await labelSetService.ResolveWorkspaceDefaultLabelSetAsync(project.WorkspaceId, ct);
    }

    private static Guid SuggestTargetStateId(string oldName, StateCategory oldCategory, List<WorkflowState> targetStates)
    {
        var sameName = targetStates.FirstOrDefault(s => string.Equals(s.Name, oldName, StringComparison.OrdinalIgnoreCase));
        if (sameName is not null)
        {
            return sameName.Id;
        }

        var sameCatDefault = targetStates.FirstOrDefault(s => s.Category == oldCategory && s.IsDefault)
            ?? targetStates.FirstOrDefault(s => s.Category == oldCategory);
        if (sameCatDefault is not null)
        {
            return sameCatDefault.Id;
        }

        return (targetStates.FirstOrDefault(s => s.IsDefault) ?? targetStates.First()).Id;
    }
}
