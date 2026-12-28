using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

public sealed partial class WorkflowTemplateService(IssuesDbContext db, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<WorkflowResponse>> ListAsync(Guid? workspaceId, CancellationToken ct = default)
    {
        var workflows = await db.Workflows
            .AsNoTracking()
            .Where(w => w.WorkspaceId == null || (workspaceId.HasValue && w.WorkspaceId == workspaceId.Value))
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .OrderBy(w => w.IsSystem ? 0 : 1)
            .ThenBy(w => w.CreatedAt)
            .ToListAsync(ct);

        Guid? defaultWorkflowId = null;
        Dictionary<Guid, int> usageByWorkflow = [];
        if (workspaceId.HasValue)
        {
            defaultWorkflowId = await db.Workspaces
                .AsNoTracking()
                .Where(ws => ws.Id == workspaceId.Value)
                .Select(ws => ws.DefaultWorkflowId)
                .FirstOrDefaultAsync(ct);

            usageByWorkflow = (await db.Projects
                .AsNoTracking()
                .Where(p => p.WorkspaceId == workspaceId.Value && p.WorkflowId != null)
                .GroupBy(p => p.WorkflowId!.Value)
                .Select(g => new { WorkflowId = g.Key, Count = g.Count() })
                .ToListAsync(ct))
                .ToDictionary(x => x.WorkflowId, x => x.Count);
        }

        return workflows
            .Select(w => ToResponse(
                w,
                usageByWorkflow.GetValueOrDefault(w.Id, 0),
                defaultWorkflowId.HasValue && defaultWorkflowId.Value == w.Id))
            .ToList();
    }

    public async Task<WorkflowOperationResult<WorkflowResponse>> CreateAsync(
        Guid workspaceId,
        CreateWorkflowRequest req,
        CancellationToken ct = default)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_name", "工作流名称不能为空且长度不能超过 128 个字符。");
        }

        var desc = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        if (desc is not null && desc.Length > 512)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_description", "工作流描述长度不能超过 512 个字符。");
        }

        var statesInput = req.States ?? [];
        var (statesValid, statesError) = ValidateStateInputs(statesInput);
        if (!statesValid)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_workflow_states", statesError!);
        }

        var key = await ResolveUniqueKeyAsync(workspaceId, req.Key, name, ct);
        if (key is null)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status409Conflict, "workflow_key_conflict", $"工作流标识 '{req.Key}' 在当前工作空间已存在。");
        }

        var workflow = new Workflow
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Key = key,
            Name = name,
            Description = desc,
            StrictTransitions = req.StrictTransitions,
            IsSystem = false,
            CreatedAt = timeProvider.GetUtcNow()
        };

        var stateByTempKey = new Dictionary<string, WorkflowState>(StringComparer.OrdinalIgnoreCase);
        var stateById = new Dictionary<Guid, WorkflowState>();
        foreach (var s in statesInput)
        {
            var entity = new WorkflowState
            {
                Id = Guid.CreateVersion7(),
                WorkflowId = workflow.Id,
                Name = s.Name.Trim(),
                Category = s.Category,
                Color = string.IsNullOrWhiteSpace(s.Color) ? "#64748b" : s.Color.Trim(),
                SortOrder = s.SortOrder,
                IsDefault = s.IsDefault
            };
            workflow.States.Add(entity);
            stateById[entity.Id] = entity;
            if (!string.IsNullOrWhiteSpace(s.TempKey))
            {
                stateByTempKey[s.TempKey.Trim()] = entity;
            }
            if (s.Id.HasValue)
            {
                stateById[s.Id.Value] = entity;
            }
        }

        var (transOk, transErr) = PopulateTransitions(workflow, req.Transitions, stateById, stateByTempKey);
        if (!transOk)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_transitions", transErr!);
        }

        db.Workflows.Add(workflow);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status409Conflict, "workflow_key_conflict", $"工作流标识 '{key}' 已存在。");
        }

        return WorkflowOperationResult<WorkflowResponse>.Ok(ToResponse(workflow, 0, false), StatusCodes.Status201Created);
    }

    public async Task<WorkflowOperationResult<WorkflowResponse>> CloneAsync(
        Guid workspaceId,
        Guid sourceWorkflowId,
        CloneWorkflowRequest? req,
        CancellationToken ct = default)
    {
        var source = await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .FirstOrDefaultAsync(
                w => w.Id == sourceWorkflowId && (w.WorkspaceId == null || w.WorkspaceId == workspaceId),
                ct);

        if (source is null)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status404NotFound, "workflow_not_found", "未找到源工作流模板。");
        }

        var targetName = string.IsNullOrWhiteSpace(req?.Name) ? $"{source.Name}（副本）" : req.Name.Trim();
        if (targetName.Length > 128)
        {
            targetName = targetName[..128];
        }

        var key = await ResolveUniqueKeyAsync(workspaceId, req?.Key, $"{source.Key}-copy", ct);
        if (key is null)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status409Conflict, "workflow_key_conflict", $"工作流标识 '{req?.Key}' 在当前工作空间已存在。");
        }

        var cloned = new Workflow
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Key = key,
            Name = targetName,
            Description = req?.Description is not null ? (string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim()) : source.Description,
            StrictTransitions = source.StrictTransitions,
            IsSystem = false,
            CreatedAt = timeProvider.GetUtcNow()
        };

        var idMap = new Dictionary<Guid, Guid>();
        foreach (var s in source.States.OrderBy(s => s.SortOrder))
        {
            var newId = Guid.CreateVersion7();
            idMap[s.Id] = newId;
            cloned.States.Add(new WorkflowState
            {
                Id = newId,
                WorkflowId = cloned.Id,
                Name = s.Name,
                Category = s.Category,
                Color = s.Color,
                SortOrder = s.SortOrder,
                IsDefault = s.IsDefault
            });
        }

        foreach (var t in source.Transitions)
        {
            if (idMap.TryGetValue(t.FromStateId, out var newFrom) &&
                idMap.TryGetValue(t.ToStateId, out var newTo) &&
                newFrom != newTo)
            {
                cloned.Transitions.Add(new WorkflowTransition
                {
                    Id = Guid.CreateVersion7(),
                    WorkflowId = cloned.Id,
                    FromStateId = newFrom,
                    ToStateId = newTo,
                    Name = t.Name
                });
            }
        }

        db.Workflows.Add(cloned);
        await db.SaveChangesAsync(ct);

        return WorkflowOperationResult<WorkflowResponse>.Ok(ToResponse(cloned, 0, false), StatusCodes.Status201Created);
    }

    public async Task<WorkflowOperationResult<WorkflowResponse>> UpdateAsync(
        Guid workspaceId,
        Guid workflowId,
        UpdateWorkflowRequest req,
        CancellationToken ct = default)
    {
        var workflow = await db.Workflows
            .Include(w => w.States)
            .Include(w => w.Transitions)
            .FirstOrDefaultAsync(w => w.Id == workflowId, ct);

        if (workflow is null || (workflow.WorkspaceId.HasValue && workflow.WorkspaceId != workspaceId))
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status404NotFound, "workflow_not_found", "未找到指定的工作流模板。");
        }

        if (workflow.IsSystem || workflow.WorkspaceId is null)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status403Forbidden, "system_workflow_readonly", "系统内置工作流模板为只读，请先克隆到工作区模板库后再编辑。");
        }

        if (req.Name is not null)
        {
            var nextName = req.Name.Trim();
            if (string.IsNullOrWhiteSpace(nextName) || nextName.Length > 128)
            {
                return WorkflowOperationResult<WorkflowResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_name", "工作流名称不能为空且长度不能超过 128 个字符。");
            }
            workflow.Name = nextName;
        }

        if (req.ClearDescription)
        {
            workflow.Description = null;
        }
        else if (req.Description is not null)
        {
            var nextDesc = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
            if (nextDesc is not null && nextDesc.Length > 512)
            {
                return WorkflowOperationResult<WorkflowResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_description", "工作流描述长度不能超过 512 个字符。");
            }
            workflow.Description = nextDesc;
        }

        if (req.StrictTransitions.HasValue)
        {
            workflow.StrictTransitions = req.StrictTransitions.Value;
        }

        var stateByTempKey = new Dictionary<string, WorkflowState>(StringComparer.OrdinalIgnoreCase);
        var stateById = workflow.States.ToDictionary(s => s.Id);

        if (req.States is not null)
        {
            var (statesValid, statesError) = ValidateStateInputs(req.States);
            if (!statesValid)
            {
                return WorkflowOperationResult<WorkflowResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_workflow_states", statesError!);
            }

            var incomingExistingIds = req.States
                .Where(s => s.Id.HasValue)
                .Select(s => s.Id!.Value)
                .ToHashSet();

            var removedStates = workflow.States
                .Where(s => !incomingExistingIds.Contains(s.Id))
                .ToList();

            var affectedCounts = removedStates.Count == 0
                ? new Dictionary<Guid, int>()
                : (await db.Tasks
                    .AsNoTracking()
                    .Where(t => removedStates.Select(r => r.Id).Contains(t.StateId))
                    .GroupBy(t => t.StateId)
                    .Select(g => new { StateId = g.Key, Count = g.Count() })
                    .ToListAsync(ct))
                    .ToDictionary(x => x.StateId, x => x.Count);

            var occupiedRemoved = removedStates
                .Where(r => affectedCounts.GetValueOrDefault(r.Id, 0) > 0)
                .ToList();

            if (occupiedRemoved.Count > 0)
            {
                var mappings = req.RemovedStateMappings ?? [];
                var survivingIds = workflow.States
                    .Select(s => s.Id)
                    .Intersect(incomingExistingIds)
                    .ToHashSet();

                // 先检查是否提供了指向外部或未知状态的非法映射目标
                foreach (var removed in occupiedRemoved)
                {
                    if (mappings.TryGetValue(removed.Id, out var targetId) && !survivingIds.Contains(targetId))
                    {
                        return WorkflowOperationResult<WorkflowResponse>.Fail(
                            StatusCodes.Status400BadRequest,
                            "invalid_state_mapping",
                            $"状态「{removed.Name}」的迁移目标 '{targetId}' 不属于当前工作流保留的状态。");
                    }
                }

                var missing = occupiedRemoved
                    .Where(r => !mappings.ContainsKey(r.Id))
                    .Select(r => new WorkflowStateInUseItem(r.Id, r.Name, affectedCounts[r.Id]))
                    .ToList();

                if (missing.Count > 0)
                {
                    return new WorkflowOperationResult<WorkflowResponse>(
                        StatusCodes.Status409Conflict,
                        StateInUseConflict: new WorkflowStateInUseConflictResponse(
                            "workflow_state_in_use",
                            "要删除的状态仍有任务占用，请为每个受影响状态指定迁移目标状态。",
                            missing));
                }
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // 1. 更新保留状态，新增新状态
            stateById.Clear();
            foreach (var input in req.States)
            {
                WorkflowState entity;
                if (input.Id.HasValue && workflow.States.FirstOrDefault(s => s.Id == input.Id.Value) is { } existing)
                {
                    existing.Name = input.Name.Trim();
                    existing.Category = input.Category;
                    existing.Color = string.IsNullOrWhiteSpace(input.Color) ? existing.Color : input.Color.Trim();
                    existing.SortOrder = input.SortOrder;
                    existing.IsDefault = input.IsDefault;
                    entity = existing;
                }
                else
                {
                    entity = new WorkflowState
                    {
                        Id = Guid.CreateVersion7(),
                        WorkflowId = workflow.Id,
                        Name = input.Name.Trim(),
                        Category = input.Category,
                        Color = string.IsNullOrWhiteSpace(input.Color) ? "#64748b" : input.Color.Trim(),
                        SortOrder = input.SortOrder,
                        IsDefault = input.IsDefault
                    };
                    db.WorkflowStates.Add(entity);
                    workflow.States.Add(entity);
                }

                stateById[entity.Id] = entity;
                if (!string.IsNullOrWhiteSpace(input.TempKey))
                {
                    stateByTempKey[input.TempKey.Trim()] = entity;
                }
            }

            // 2. 先迁移被占用状态的任务，再删除旧状态
            if (occupiedRemoved.Count > 0 && req.RemovedStateMappings is not null)
            {
                var now = timeProvider.GetUtcNow();
                foreach (var removed in occupiedRemoved)
                {
                    var targetId = req.RemovedStateMappings[removed.Id];
                    var targetState = stateById[targetId];
                    var tasksToMigrate = await db.Tasks
                        .Where(t => t.StateId == removed.Id)
                        .ToListAsync(ct);

                    foreach (var task in tasksToMigrate)
                    {
                        task.StateId = targetId;
                        task.UpdatedAt = now;
                        if (targetState.Category == StateCategory.Closed)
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
            }

            await db.SaveChangesAsync(ct);

            foreach (var removed in removedStates)
            {
                workflow.States.Remove(removed);
                db.WorkflowStates.Remove(removed);
            }

            if (req.Transitions is not null)
            {
                var (tOk, tErr) = ReplaceTransitions(workflow, req.Transitions, stateById, stateByTempKey);
                if (!tOk)
                {
                    await tx.RollbackAsync(ct);
                    return WorkflowOperationResult<WorkflowResponse>.Fail(
                        StatusCodes.Status400BadRequest, "invalid_transitions", tErr!);
                }
            }
            else
            {
                // 清理指向已删除状态的旧流转边
                var removedIds = removedStates.Select(r => r.Id).ToHashSet();
                var staleTransitions = workflow.Transitions
                    .Where(t => removedIds.Contains(t.FromStateId) || removedIds.Contains(t.ToStateId))
                    .ToList();
                foreach (var st in staleTransitions)
                {
                    workflow.Transitions.Remove(st);
                    db.WorkflowTransitions.Remove(st);
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        else if (req.Transitions is not null)
        {
            var (tOk, tErr) = ReplaceTransitions(workflow, req.Transitions, stateById, stateByTempKey);
            if (!tOk)
            {
                return WorkflowOperationResult<WorkflowResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_transitions", tErr!);
            }

            await db.SaveChangesAsync(ct);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        var usageCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.WorkspaceId == workspaceId && p.WorkflowId == workflow.Id, ct);
        var isDefault = await db.Workspaces
            .AsNoTracking()
            .AnyAsync(ws => ws.Id == workspaceId && ws.DefaultWorkflowId == workflow.Id, ct);

        return WorkflowOperationResult<WorkflowResponse>.Ok(ToResponse(workflow, usageCount, isDefault));
    }

    public async Task<WorkflowOperationResult<bool>> DeleteAsync(
        Guid workspaceId,
        Guid workflowId,
        CancellationToken ct = default)
    {
        var workflow = await db.Workflows.FirstOrDefaultAsync(w => w.Id == workflowId, ct);
        if (workflow is null || (workflow.WorkspaceId.HasValue && workflow.WorkspaceId != workspaceId))
        {
            return WorkflowOperationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "workflow_not_found", "未找到指定的工作流模板。");
        }

        if (workflow.IsSystem || workflow.WorkspaceId is null)
        {
            return WorkflowOperationResult<bool>.Fail(
                StatusCodes.Status409Conflict, "workflow_in_use", "系统内置工作流模板不可删除。");
        }

        var isDefault = await db.Workspaces
            .AsNoTracking()
            .AnyAsync(ws => ws.Id == workspaceId && ws.DefaultWorkflowId == workflowId, ct);
        if (isDefault)
        {
            return WorkflowOperationResult<bool>.Fail(
                StatusCodes.Status409Conflict, "workflow_in_use", "该工作流当前为工作区默认模板，请先切换默认工作流后再删除。");
        }

        var usageCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.WorkflowId == workflowId, ct);
        if (usageCount > 0)
        {
            return WorkflowOperationResult<bool>.Fail(
                StatusCodes.Status409Conflict, "workflow_in_use", $"该工作流仍被 {usageCount} 个项目引用，请先将相关项目迁移至其他工作流后再删除。");
        }

        var taskCount = await db.Tasks
            .AsNoTracking()
            .CountAsync(t => t.State!.WorkflowId == workflowId, ct);
        if (taskCount > 0)
        {
            return WorkflowOperationResult<bool>.Fail(
                StatusCodes.Status409Conflict, "workflow_in_use", $"该工作流仍有 {taskCount} 个任务占用其状态，不可删除。");
        }

        db.Workflows.Remove(workflow);
        await db.SaveChangesAsync(ct);
        return WorkflowOperationResult<bool>.Ok(true, StatusCodes.Status204NoContent);
    }

    public async Task<WorkflowOperationResult<WorkflowResponse>> SetDefaultAsync(
        Guid workspaceId,
        Guid workflowId,
        CancellationToken ct = default)
    {
        var workflow = await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .FirstOrDefaultAsync(w => w.Id == workflowId && (w.WorkspaceId == null || w.WorkspaceId == workspaceId), ct);

        if (workflow is null)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status404NotFound, "workflow_not_found", "未找到指定的工作流模板。");
        }

        var workspace = await db.Workspaces.FirstOrDefaultAsync(ws => ws.Id == workspaceId, ct);
        if (workspace is null)
        {
            return WorkflowOperationResult<WorkflowResponse>.Fail(
                StatusCodes.Status404NotFound, "workspace_not_found", "未找到指定的工作空间。");
        }

        workspace.DefaultWorkflowId = workflow.Id;
        workspace.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var usageCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.WorkspaceId == workspaceId && p.WorkflowId == workflow.Id, ct);

        return WorkflowOperationResult<WorkflowResponse>.Ok(ToResponse(workflow, usageCount, true));
    }

    public static WorkflowResponse ToResponse(Workflow w, int usageCount, bool isWorkspaceDefault) =>
        new(
            w.Id,
            w.WorkspaceId,
            w.Key,
            w.Name,
            w.Description,
            w.StrictTransitions,
            w.IsSystem,
            w.States
                .OrderBy(s => s.SortOrder)
                .Select(s => new WorkflowStateResponse(
                    s.Id,
                    s.Name,
                    s.Category,
                    s.Color,
                    s.SortOrder,
                    s.IsDefault))
                .ToList(),
            w.Transitions
                .Select(t => new WorkflowTransitionResponse(t.Id, t.FromStateId, t.ToStateId, t.Name))
                .ToList(),
            usageCount,
            isWorkspaceDefault);

    private (bool Ok, string? Error) ReplaceTransitions(
        Workflow workflow,
        IReadOnlyList<WorkflowTransitionInput> inputs,
        Dictionary<Guid, WorkflowState> stateById,
        Dictionary<string, WorkflowState> stateByTempKey)
    {
        var existing = workflow.Transitions.ToList();
        foreach (var old in existing)
        {
            workflow.Transitions.Remove(old);
            db.WorkflowTransitions.Remove(old);
        }

        return PopulateTransitions(workflow, inputs, stateById, stateByTempKey);
    }

    private (bool Ok, string? Error) PopulateTransitions(
        Workflow workflow,
        IReadOnlyList<WorkflowTransitionInput>? inputs,
        Dictionary<Guid, WorkflowState> stateById,
        Dictionary<string, WorkflowState> stateByTempKey)
    {
        if (inputs is null || inputs.Count == 0)
        {
            return (true, null);
        }

        var seen = new HashSet<(Guid, Guid)>();
        foreach (var item in inputs)
        {
            var from = ResolveStateRef(item.FromStateId, item.FromTempKey, stateById, stateByTempKey);
            var to = ResolveStateRef(item.ToStateId, item.ToTempKey, stateById, stateByTempKey);
            if (from is null || to is null)
            {
                return (false, "流转规则引用了不存在的工作流状态。");
            }

            if (from.Id == to.Id)
            {
                return (false, "流转规则的起点和终点状态不能相同。");
            }

            if (!seen.Add((from.Id, to.Id)))
            {
                continue;
            }

            var tName = string.IsNullOrWhiteSpace(item.Name) ? null : item.Name.Trim();
            if (tName is not null && tName.Length > 64)
            {
                return (false, "流转名称长度不能超过 64 个字符。");
            }

            var transition = new WorkflowTransition
            {
                Id = Guid.CreateVersion7(),
                WorkflowId = workflow.Id,
                FromStateId = from.Id,
                ToStateId = to.Id,
                Name = tName
            };
            workflow.Transitions.Add(transition);
            if (db.Entry(workflow).State != EntityState.Detached && db.Entry(workflow).State != EntityState.Added)
            {
                db.WorkflowTransitions.Add(transition);
            }
        }

        return (true, null);
    }

    private static WorkflowState? ResolveStateRef(
        Guid? stateId,
        string? tempKey,
        Dictionary<Guid, WorkflowState> stateById,
        Dictionary<string, WorkflowState> stateByTempKey)
    {
        if (stateId.HasValue && stateById.TryGetValue(stateId.Value, out var byId))
        {
            return byId;
        }
        if (!string.IsNullOrWhiteSpace(tempKey) && stateByTempKey.TryGetValue(tempKey.Trim(), out var byTemp))
        {
            return byTemp;
        }
        return null;
    }

    private static (bool Valid, string? Error) ValidateStateInputs(IReadOnlyList<WorkflowStateInput> states)
    {
        if (states.Count < 2)
        {
            return (false, "工作流至少需要包含 2 个状态（至少 1 个 Open 和 1 个 Closed）。");
        }

        if (!states.Any(s => s.Category == StateCategory.Open))
        {
            return (false, "工作流至少需要包含 1 个 Open 类别的状态。");
        }

        if (!states.Any(s => s.Category == StateCategory.Closed))
        {
            return (false, "工作流至少需要包含 1 个 Closed 类别的状态。");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in states)
        {
            var n = s.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(n) || n.Length > 64)
            {
                return (false, "状态名称不能为空且长度不能超过 64 个字符。");
            }
            if (!names.Add(n))
            {
                return (false, $"工作流内存在重复的状态名称 '{n}'。");
            }
        }

        return (true, null);
    }

    private async Task<string?> ResolveUniqueKeyAsync(Guid workspaceId, string? rawKey, string fallbackSource, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(rawKey))
        {
            var normalized = NormalizeKey(rawKey);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return null;
            }
            var exists = await db.Workflows
                .AsNoTracking()
                .AnyAsync(w => w.WorkspaceId == workspaceId && w.Key == normalized, ct);
            return exists ? null : normalized;
        }

        var baseKey = NormalizeKey(fallbackSource);
        if (string.IsNullOrWhiteSpace(baseKey))
        {
            baseKey = "workflow";
        }
        if (baseKey.Length > 48)
        {
            baseKey = baseKey[..48];
        }

        var candidate = baseKey;
        var suffix = 2;
        while (await db.Workflows.AsNoTracking().AnyAsync(w => w.WorkspaceId == workspaceId && w.Key == candidate, ct))
        {
            candidate = $"{baseKey}-{suffix++}";
        }
        return candidate;
    }

    private static string NormalizeKey(string raw)
    {
        var lower = raw.Trim().ToLowerInvariant();
        var slug = NonSlugRegex().Replace(lower, "-").Trim('-');
        return slug.Length > 64 ? slug[..64] : slug;
    }

    [GeneratedRegex(@"[^a-z0-9_-]+")]
    private static partial Regex NonSlugRegex();
}
