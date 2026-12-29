using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Abstractions.Extensibility;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Labels;
using Noa.Atlas.Modules.Issues.Features.Projects;
using Noa.Atlas.Modules.Issues.Features.Workflows;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

public sealed record CreateTaskInput(
    Guid? ProjectId,
    string? ProjectKey,
    string Title,
    string? DescriptionMd = null,
    string? Emoji = null,
    Guid? StateId = null,
    StateCategory? InitialCategory = null,
    TaskPriority Priority = TaskPriority.Medium,
    Guid? ParentTaskId = null,
    Guid? AssigneePrincipalId = null,
    Guid? CycleId = null,
    Guid? WorkspaceId = null,
    IReadOnlyList<Guid>? LabelIds = null,
    Dictionary<string, JsonElement>? Metadata = null);

public sealed record UpdateTaskInput(
    string? Title = null,
    string? DescriptionMd = null,
    string? Emoji = null,
    Guid? StateId = null,
    StateCategory? TargetCategory = null,
    TaskResolution? Resolution = null,
    TaskPriority? Priority = null,
    double? SortOrder = null,
    Guid? AssigneePrincipalId = null,
    bool ClearAssignee = false,
    Guid? ParentTaskId = null,
    bool ClearParent = false,
    Guid? MoveToProjectId = null,
    string? NewShortKey = null,
    string? SummaryComment = null,
    bool IsAgentSummary = false,
    IReadOnlyList<Guid>? LabelIds = null,
    IReadOnlyList<Guid>? AddLabelIds = null,
    IReadOnlyList<Guid>? RemoveLabelIds = null,
    Dictionary<string, JsonElement>? Metadata = null);

public sealed class TaskService(
    IssuesDbContext db,
    ProjectsService projectsService,
    WorkflowService workflowService,
    TaskLabelsService taskLabelsService,
    IEnumerable<ITransitionGuard> transitionGuards,
    IEnumerable<ITaskLifecycleHook> lifecycleHooks)
{
    public async Task<TaskItem> CreateTaskAsync(CreateTaskInput input, Guid actorPrincipalId, CancellationToken ct = default)
    {
        Project? targetProject = null;
        if (input.ProjectId.HasValue)
        {
            targetProject = await db.Projects.FirstOrDefaultAsync(p => p.Id == input.ProjectId.Value, ct);
        }
        else if (!string.IsNullOrWhiteSpace(input.ProjectKey))
        {
            var key = input.ProjectKey.Trim().ToUpperInvariant();
            var projectQuery = db.Projects.AsQueryable();
            if (input.WorkspaceId.HasValue)
            {
                projectQuery = projectQuery.Where(p => p.WorkspaceId == input.WorkspaceId.Value);
            }
            targetProject = await projectQuery.FirstOrDefaultAsync(p => p.KeyPrefix == key, ct);
        }
        else
        {
            // 速记兜底：优先找当前用户在当前 Workspace 下的隐性项目
            var projectQuery = db.Projects.Where(p => p.OwnerPrincipalId == actorPrincipalId);
            if (input.WorkspaceId.HasValue)
            {
                projectQuery = projectQuery.Where(p => p.WorkspaceId == input.WorkspaceId.Value);
            }
            targetProject = await projectQuery
                .OrderBy(p => p.IsImplicit ? 0 : 1)
                .ThenBy(p => p.CreatedAt)
                .FirstOrDefaultAsync(ct);
        }

        if (targetProject is null)
        {
            throw new InvalidOperationException("未找到目标项目。");
        }

        if (input.ParentTaskId.HasValue)
        {
            var parentError = await ValidateParentTaskAsync(null, targetProject.WorkspaceId, input.ParentTaskId.Value, ct);
            if (parentError is not null)
            {
                throw new InvalidOperationException(parentError);
            }
        }

        var wf = await workflowService.ResolveProjectWorkflowAsync(targetProject.Id, ct);
        WorkflowState state;
        if (input.StateId.HasValue)
        {
            state = wf.States.FirstOrDefault(s => s.Id == input.StateId.Value)
                ?? throw new InvalidOperationException("指定的状态不属于当前项目工作流。");
        }
        else
        {
            state = await workflowService.GetDefaultStateForCategoryAsync(
                wf.Id,
                input.InitialCategory ?? StateCategory.Open,
                ct);
        }

        var ns = await projectsService.ResolveNamespaceAsync(targetProject.Id, ct);
        var seqNum = await projectsService.NextSequenceNumberAsync(ns.NamespaceProjectId, ct);
        var shortKey = string.IsNullOrWhiteSpace(ns.KeyPrefix) ? null : $"{ns.KeyPrefix}-{seqNum}";

        var metadataJson = TaskMetadataHelper.EmptyJson;
        if (input.Metadata is { Count: > 0 })
        {
            if (!TaskMetadataHelper.TryMergeMetadata(null, input.Metadata, out metadataJson, out var metadataError))
            {
                throw new InvalidOperationException(metadataError ?? "无效的 metadata。");
            }
        }

        var task = new TaskItem
        {
            WorkspaceId = targetProject.WorkspaceId,
            ProjectId = targetProject.Id,
            NamespaceProjectId = ns.NamespaceProjectId,
            SeqNum = seqNum,
            ShortKey = shortKey,
            ParentTaskId = input.ParentTaskId,
            StateId = state.Id,
            Resolution = state.Category == StateCategory.Closed ? TaskResolution.Completed : TaskResolution.None,
            Title = input.Title.Trim(),
            DescriptionMd = string.IsNullOrWhiteSpace(input.DescriptionMd) ? null : input.DescriptionMd,
            Emoji = string.IsNullOrWhiteSpace(input.Emoji) ? null : input.Emoji.Trim(),
            Priority = input.Priority,
            SortOrder = seqNum * 1000d,
            AssigneePrincipalId = input.AssigneePrincipalId,
            CreatorPrincipalId = actorPrincipalId,
            MetadataJson = metadataJson,
            ClosedAt = state.Category == StateCategory.Closed ? DateTimeOffset.UtcNow : null
        };

        db.Tasks.Add(task);

        var (labelsOk, labelsError) = await taskLabelsService.ApplyInitialLabelsAsync(
            task,
            targetProject.WorkspaceId,
            input.LabelIds,
            ct);
        if (!labelsOk)
        {
            throw new InvalidOperationException(labelsError ?? "标签校验失败。");
        }

        if (input.CycleId.HasValue)
        {
            // 提前校验 Cycle 存在且与目标项目同属一个 Workspace，避免外键违规或跨 Workspace 挂载
            var cycle = await db.Cycles
                .AsNoTracking()
                .Where(c => c.Id == input.CycleId.Value)
                .Select(c => new { c.Id, c.WorkspaceId })
                .FirstOrDefaultAsync(ct);
            if (cycle is null)
            {
                throw new InvalidOperationException("指定的 Cycle 不存在。");
            }
            if (cycle.WorkspaceId != targetProject.WorkspaceId)
            {
                throw new InvalidOperationException("不能将任务关联到其他工作空间的 Cycle。");
            }

            db.CycleTasks.Add(new CycleTask
            {
                CycleId = input.CycleId.Value,
                TaskId = task.Id,
                SortOrder = task.SortOrder
            });
        }

        db.TaskActivities.Add(new TaskActivity
        {
            TaskId = task.Id,
            ActorPrincipalId = actorPrincipalId,
            Action = "CREATED",
            NewValue = task.Title
        });

        if (task.ParentTaskId.HasValue)
        {
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.ParentTaskId.Value,
                ActorPrincipalId = actorPrincipalId,
                Action = "UPDATED",
                Field = "subtask",
                NewValue = task.ShortKey ?? $"#{task.Number}"
            });
        }

        await db.SaveChangesAsync(ct);

        await EmitHooksAsync(new TaskLifecycleEvent(
            task.Id, task.Number, task.ShortKey, task.ProjectId, actorPrincipalId, "CREATED", state.Category, DateTimeOffset.UtcNow), ct);

        return task;
    }

    public async Task<(bool Ok, string? Error, TaskItem? Task)> UpdateTaskAsync(
        TaskItem task,
        UpdateTaskInput input,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        var currentState = await db.WorkflowStates.FirstAsync(s => s.Id == task.StateId, ct);

        // 1. 跨项目迁移与自动工作流映射
        if (input.MoveToProjectId.HasValue && input.MoveToProjectId.Value != task.ProjectId)
        {
            var sourceWorkspaceId = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == task.ProjectId)
                .Select(p => (Guid?)p.WorkspaceId)
                .FirstOrDefaultAsync(ct);

            var targetProject = await db.Projects.FirstOrDefaultAsync(p => p.Id == input.MoveToProjectId.Value, ct);
            if (targetProject is null)
            {
                return (false, "目标项目不存在。", null);
            }

            if (sourceWorkspaceId.HasValue && targetProject.WorkspaceId != sourceWorkspaceId.Value)
            {
                return (false, "不能跨工作空间移动任务。", null);
            }

            if (!string.IsNullOrWhiteSpace(task.ShortKey))
            {
                var oldKey = task.ShortKey;
                if (!await db.TaskKeyAliases.AnyAsync(a => a.WorkspaceId == task.WorkspaceId && a.OldKey == oldKey, ct))
                {
                    db.TaskKeyAliases.Add(new TaskKeyAlias { WorkspaceId = task.WorkspaceId, OldKey = oldKey, TaskId = task.Id });
                }
            }

            var ns = await projectsService.ResolveNamespaceAsync(targetProject.Id, ct);
            var seqNum = await projectsService.NextSequenceNumberAsync(ns.NamespaceProjectId, ct);
            var nextShortKey = string.IsNullOrWhiteSpace(ns.KeyPrefix) ? null : $"{ns.KeyPrefix}-{seqNum}";

            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "MOVED_PROJECT",
                Field = "project",
                OldValue = task.ShortKey ?? $"#{task.Number}",
                NewValue = nextShortKey ?? $"#{task.Number}"
            });

            task.WorkspaceId = targetProject.WorkspaceId;
            task.ProjectId = targetProject.Id;
            task.NamespaceProjectId = ns.NamespaceProjectId;
            task.SeqNum = seqNum;
            task.ShortKey = nextShortKey;

            var targetWf = await workflowService.ResolveProjectWorkflowAsync(targetProject.Id, ct);
            if (targetWf.States.All(s => s.Id != task.StateId))
            {
                var mapped = await workflowService.GetDefaultStateForCategoryAsync(targetWf.Id, currentState.Category, ct);
                task.StateId = mapped.Id;
                currentState = mapped;
            }

            // 跨项目移动时保留 Workspace 标签，清理原项目专属标签
            await taskLabelsService.CleanupForeignProjectLabelsOnMoveAsync(task, targetProject.Id, actorPrincipalId, ct);
        }

        // 2. 单独修改短 ID（保留历史别名）
        if (!string.IsNullOrWhiteSpace(input.NewShortKey))
        {
            var nextKey = input.NewShortKey.Trim().ToUpperInvariant();
            if (!string.Equals(task.ShortKey, nextKey, StringComparison.Ordinal))
            {
                if (await db.Tasks.AnyAsync(t => t.WorkspaceId == task.WorkspaceId && t.ShortKey == nextKey && t.Id != task.Id, ct) ||
                    await db.TaskKeyAliases.AnyAsync(a => a.WorkspaceId == task.WorkspaceId && a.OldKey == nextKey && a.TaskId != task.Id, ct))
                {
                    return (false, $"短 ID '{nextKey}' 已被其他任务或历史别名占用。", null);
                }

                if (!string.IsNullOrWhiteSpace(task.ShortKey))
                {
                    var oldKey = task.ShortKey;
                    if (!await db.TaskKeyAliases.AnyAsync(a => a.WorkspaceId == task.WorkspaceId && a.OldKey == oldKey, ct))
                    {
                        db.TaskKeyAliases.Add(new TaskKeyAlias { WorkspaceId = task.WorkspaceId, OldKey = oldKey, TaskId = task.Id });
                    }
                }

                db.TaskActivities.Add(new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = actorPrincipalId,
                    Action = "RENAMED_KEY",
                    Field = "shortKey",
                    OldValue = task.ShortKey,
                    NewValue = nextKey
                });

                task.ShortKey = nextKey;
            }
        }

        // 3. 状态流转（支持直接指定 StateId 或按 Category 切换，兼容二态/三态/多态预设）
        Workflow? resolvedWorkflow = null;
        WorkflowState? targetState = null;
        if (input.StateId.HasValue && input.StateId.Value != task.StateId)
        {
            resolvedWorkflow = await workflowService.ResolveProjectWorkflowAsync(task.ProjectId, ct);
            targetState = resolvedWorkflow.States.FirstOrDefault(s => s.Id == input.StateId.Value);
            if (targetState is null)
            {
                return (false, "目标状态不属于当前项目的工作流方案。", null);
            }
        }
        else if (input.TargetCategory.HasValue && input.TargetCategory.Value != currentState.Category)
        {
            resolvedWorkflow = await workflowService.ResolveProjectWorkflowAsync(task.ProjectId, ct);
            targetState = await workflowService.GetDefaultStateForCategoryAsync(resolvedWorkflow.Id, input.TargetCategory.Value, ct);
        }

        if (targetState is not null && targetState.Id != task.StateId)
        {
            resolvedWorkflow ??= await workflowService.ResolveProjectWorkflowAsync(task.ProjectId, ct);
            var transitionCheck = WorkflowService.ValidateTransition(resolvedWorkflow, currentState.Id, targetState.Id);
            if (!transitionCheck.Allowed)
            {
                return (false, $"invalid_state_transition:{transitionCheck.ErrorMessage}", null);
            }
            var unresolvedBlockers = await db.TaskLinks
                .AsNoTracking()
                .Where(l => l.TargetTaskId == task.Id && l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking)
                .Join(db.Tasks, l => l.SourceTaskId, s => s.Id, (_, s) => s)
                .Join(db.WorkflowStates, s => s.StateId, ws => ws.Id, (_, ws) => ws.Category)
                .CountAsync(cat => cat != StateCategory.Closed, ct);

            var guardCtx = new TransitionGuardContext(
                task.Id,
                task.ProjectId,
                actorPrincipalId,
                currentState.Id,
                currentState.Category,
                targetState.Id,
                targetState.Category,
                input.Resolution ?? task.Resolution,
                input.SummaryComment,
                unresolvedBlockers);

            foreach (var guard in transitionGuards)
            {
                var result = await guard.EvaluateAsync(guardCtx, ct);
                if (!result.Allowed)
                {
                    return (false, result.Reason ?? $"流转被门禁 {guard.Key} 拦截。", null);
                }
            }

            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "STATE_CHANGED",
                Field = "state",
                OldValue = currentState.Name,
                NewValue = targetState.Name,
                DetailMd = input.SummaryComment,
                IsAgentSummary = input.IsAgentSummary
            });

            task.StateId = targetState.Id;
            currentState = targetState;

            if (targetState.Category == StateCategory.Closed)
            {
                task.ClosedAt = DateTimeOffset.UtcNow;
                if (task.Resolution == TaskResolution.None && !input.Resolution.HasValue)
                {
                    task.Resolution = TaskResolution.Completed;
                }
            }
            else
            {
                task.ClosedAt = null;
                if (!input.Resolution.HasValue)
                {
                    task.Resolution = TaskResolution.None;
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(input.SummaryComment))
        {
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "COMMENTED",
                DetailMd = input.SummaryComment.Trim(),
                IsAgentSummary = input.IsAgentSummary
            });
        }

        if (input.Resolution.HasValue && input.Resolution.Value != task.Resolution)
        {
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "UPDATED",
                Field = "resolution",
                OldValue = task.Resolution.ToString(),
                NewValue = input.Resolution.Value.ToString()
            });
            task.Resolution = input.Resolution.Value;
        }

        if (!string.IsNullOrWhiteSpace(input.Title) && !string.Equals(task.Title, input.Title.Trim(), StringComparison.Ordinal))
        {
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "UPDATED",
                Field = "title",
                OldValue = task.Title,
                NewValue = input.Title.Trim()
            });
            task.Title = input.Title.Trim();
        }

        if (input.DescriptionMd is not null)
        {
            var nextDesc = string.IsNullOrWhiteSpace(input.DescriptionMd) ? null : input.DescriptionMd;
            if (!string.Equals(task.DescriptionMd, nextDesc, StringComparison.Ordinal))
            {
                db.TaskActivities.Add(new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = actorPrincipalId,
                    Action = "UPDATED",
                    Field = "description"
                });
                task.DescriptionMd = nextDesc;
            }
        }

        if (input.Emoji is not null)
        {
            task.Emoji = string.IsNullOrWhiteSpace(input.Emoji) ? null : input.Emoji.Trim();
        }

        if (input.Priority.HasValue && input.Priority.Value != task.Priority)
        {
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "UPDATED",
                Field = "priority",
                OldValue = task.Priority.ToString(),
                NewValue = input.Priority.Value.ToString()
            });
            task.Priority = input.Priority.Value;
        }

        if (input.SortOrder.HasValue)
        {
            task.SortOrder = input.SortOrder.Value;
        }

        if (input.ClearAssignee)
        {
            if (task.AssigneePrincipalId.HasValue)
            {
                var oldAssigneeName = await db.Principals
                    .AsNoTracking()
                    .Where(p => p.Id == task.AssigneePrincipalId.Value)
                    .Select(p => p.DisplayName)
                    .FirstOrDefaultAsync(ct);
                db.TaskActivities.Add(new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = actorPrincipalId,
                    Action = "UPDATED",
                    Field = "assignee",
                    OldValue = oldAssigneeName,
                    NewValue = null
                });
            }
            task.AssigneePrincipalId = null;
        }
        else if (input.AssigneePrincipalId.HasValue && input.AssigneePrincipalId.Value != task.AssigneePrincipalId)
        {
            var oldAssigneeName = task.AssigneePrincipalId.HasValue
                ? await db.Principals.AsNoTracking()
                    .Where(p => p.Id == task.AssigneePrincipalId.Value)
                    .Select(p => p.DisplayName)
                    .FirstOrDefaultAsync(ct)
                : null;
            var newAssigneeName = await db.Principals
                .AsNoTracking()
                .Where(p => p.Id == input.AssigneePrincipalId.Value)
                .Select(p => p.DisplayName)
                .FirstOrDefaultAsync(ct);
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = task.Id,
                ActorPrincipalId = actorPrincipalId,
                Action = "UPDATED",
                Field = "assignee",
                OldValue = oldAssigneeName,
                NewValue = newAssigneeName
            });
            task.AssigneePrincipalId = input.AssigneePrincipalId.Value;
        }

        if (input.ClearParent)
        {
            if (task.ParentTaskId.HasValue)
            {
                db.TaskActivities.Add(new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = actorPrincipalId,
                    Action = "UPDATED",
                    Field = "parent",
                    OldValue = task.ParentTaskId.Value.ToString(),
                    NewValue = null
                });
            }
            task.ParentTaskId = null;
        }
        else if (input.ParentTaskId.HasValue)
        {
            var workspaceId = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == task.ProjectId)
                .Select(p => p.WorkspaceId)
                .FirstAsync(ct);

            var parentError = await ValidateParentTaskAsync(task.Id, workspaceId, input.ParentTaskId.Value, ct);
            if (parentError is not null)
            {
                return (false, parentError, null);
            }

            if (task.ParentTaskId != input.ParentTaskId.Value)
            {
                db.TaskActivities.Add(new TaskActivity
                {
                    TaskId = task.Id,
                    ActorPrincipalId = actorPrincipalId,
                    Action = "UPDATED",
                    Field = "parent",
                    OldValue = task.ParentTaskId?.ToString(),
                    NewValue = input.ParentTaskId.Value.ToString()
                });
                task.ParentTaskId = input.ParentTaskId.Value;
            }
        }

        if (input.LabelIds is not null || input.AddLabelIds is not null || input.RemoveLabelIds is not null)
        {
            var taskWorkspaceId = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == task.ProjectId)
                .Select(p => p.WorkspaceId)
                .FirstAsync(ct);

            var (labelsOk, labelsError) = await taskLabelsService.UpdateTaskLabelsAsync(
                task,
                taskWorkspaceId,
                input.LabelIds,
                input.AddLabelIds,
                input.RemoveLabelIds,
                actorPrincipalId,
                ct);
            if (!labelsOk)
            {
                return (false, labelsError ?? "更新任务标签失败。", null);
            }
        }

        if (input.Metadata is { Count: > 0 })
        {
            if (!TaskMetadataHelper.TryMergeMetadata(task.MetadataJson, input.Metadata, out var mergedMetadata, out var metadataError))
            {
                return (false, metadataError ?? "无效的 metadata。", null);
            }

            task.MetadataJson = mergedMetadata;
        }

        task.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await EmitHooksAsync(new TaskLifecycleEvent(
            task.Id, task.Number, task.ShortKey, task.ProjectId, actorPrincipalId, "UPDATED", currentState.Category, DateTimeOffset.UtcNow), ct);

        return (true, null, task);
    }

    private async Task<string?> ValidateParentTaskAsync(
        Guid? currentTaskId,
        Guid targetWorkspaceId,
        Guid parentTaskId,
        CancellationToken ct)
    {
        if (currentTaskId.HasValue && parentTaskId == currentTaskId.Value)
        {
            return "任务不能将自身设为父任务。";
        }

        var parent = await db.Tasks
            .AsNoTracking()
            .Where(t => t.Id == parentTaskId)
            .Select(t => new { t.Id, WorkspaceId = t.Project!.WorkspaceId })
            .FirstOrDefaultAsync(ct);
        if (parent is null)
        {
            return "指定的父任务不存在。";
        }

        if (parent.WorkspaceId != targetWorkspaceId)
        {
            return "不能将其他工作空间的任务设为父任务。";
        }

        if (currentTaskId.HasValue)
        {
            var createsCycle = await db.Database
                .SqlQueryRaw<int>(
                    """
                    WITH RECURSIVE ancestors(id, parent_id, depth) AS (
                        SELECT id, parent_task_id, 1
                        FROM issues.tasks
                        WHERE id = {0}
                        UNION ALL
                        SELECT t.id, t.parent_task_id, a.depth + 1
                        FROM issues.tasks t
                        INNER JOIN ancestors a ON t.id = a.parent_id
                        WHERE a.parent_id IS NOT NULL AND a.depth < 128
                    )
                    SELECT COUNT(*)::int AS "Value" FROM ancestors WHERE id = {1}
                    """,
                    parentTaskId,
                    currentTaskId.Value)
                .FirstAsync(ct);

            if (createsCycle > 0)
            {
                return "检测到父子任务闭环（目标父任务是当前任务的后代），已拒绝修改。";
            }
        }

        return null;
    }

    private async Task EmitHooksAsync(TaskLifecycleEvent evt, CancellationToken ct)
    {
        foreach (var hook in lifecycleHooks)
        {
            await hook.OnTaskEventAsync(evt, ct);
        }
    }
}
