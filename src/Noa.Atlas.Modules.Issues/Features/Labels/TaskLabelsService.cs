using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

public sealed partial class TaskLabelsService(
    IssuesDbContext db,
    LabelSetService labelSetService,
    WorkspaceAccessService workspaceAccess,
    ProjectAccessService projectAccess,
    TimeProvider timeProvider)
{
    public const string WorkspaceScope = "workspace";
    public const string TemplateScope = "template";

    private static readonly HashSet<string> AllowedSemanticColors = new(StringComparer.OrdinalIgnoreCase)
    {
        "slate", "gray", "zinc", "neutral", "stone",
        "red", "orange", "amber", "yellow", "lime",
        "green", "emerald", "teal", "cyan", "sky",
        "blue", "indigo", "violet", "purple", "fuchsia",
        "pink", "rose"
    };

    public static IReadOnlyList<TaskLabel> CreateDefaultSeedLabels(Guid workspaceId, Guid labelSetId, DateTimeOffset now) =>
        DefaultLabelSeeds.Create(workspaceId, labelSetId, now);

    public static Task EnsureDefaultWorkspaceLabelsAsync(
        IssuesDbContext db,
        Guid workspaceId,
        DateTimeOffset now,
        CancellationToken ct = default) =>
        LabelSetService.EnsureDefaultLabelSetAsync(db, workspaceId, now, ct);

    public static void EnsureDefaultWorkspaceLabelsSync(
        IssuesDbContext db,
        Guid workspaceId,
        DateTimeOffset now) =>
        LabelSetService.EnsureDefaultLabelSetSync(db, workspaceId, now);

    public static TaskLabelBadgeDto ToBadge(TaskLabel label) =>
        new(
            label.Id,
            label.Name,
            label.Color,
            label.GroupKey,
            label.GroupName,
            WorkspaceScope);

    public static TaskLabelResponse ToResponse(TaskLabel label, string? labelSetName = null) =>
        new(
            label.Id,
            label.WorkspaceId,
            null,
            label.Name,
            label.Color,
            label.Description,
            label.GroupKey,
            label.GroupName,
            label.SortOrder,
            WorkspaceScope,
            label.CreatedAt,
            label.UpdatedAt,
            label.LabelSetId,
            labelSetName ?? label.LabelSet?.Name);

    public static bool IsValidColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return false;
        }

        var trimmed = color.Trim();
        if (trimmed.Length > 24)
        {
            return false;
        }

        return HexColorRegex().IsMatch(trimmed) || AllowedSemanticColors.Contains(trimmed);
    }

    public static (bool Valid, string? Normalized) NormalizeGroupKey(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (true, null);
        }

        var normalized = raw.Trim().ToLowerInvariant();
        if (normalized.Length > 48 || !GroupKeyRegex().IsMatch(normalized))
        {
            return (false, null);
        }

        return (true, normalized);
    }

    public async Task<Dictionary<Guid, IReadOnlyList<TaskLabelBadgeDto>>> LoadBadgesForTasksAsync(
        IReadOnlyCollection<Guid> taskIds,
        CancellationToken ct = default)
    {
        if (taskIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<TaskLabelBadgeDto>>();
        }

        var rows = await db.TaskItemLabels
            .AsNoTracking()
            .Where(tl => taskIds.Contains(tl.TaskItemId))
            .Select(tl => new
            {
                tl.TaskItemId,
                tl.Label!.Id,
                tl.Label.Name,
                tl.Label.Color,
                tl.Label.GroupKey,
                tl.Label.GroupName,
                tl.Label.SortOrder
            })
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.TaskItemId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<TaskLabelBadgeDto>)g
                    .Select(x => new TaskLabelBadgeDto(
                        x.Id,
                        x.Name,
                        x.Color,
                        x.GroupKey,
                        x.GroupName,
                        WorkspaceScope))
                    .ToList());
    }

    public async Task<(bool Ok, string? Error)> ApplyInitialLabelsAsync(
        TaskItem task,
        Guid workspaceId,
        IReadOnlyList<Guid>? labelIds,
        CancellationToken ct = default)
    {
        if (labelIds is null || labelIds.Count == 0)
        {
            return (true, null);
        }

        var effectiveSet = await labelSetService.ResolveProjectLabelSetAsync(task.ProjectId, ct);
        var distinctIds = labelIds.Distinct().ToList();
        var candidates = await db.TaskLabels
            .AsNoTracking()
            .Where(l => distinctIds.Contains(l.Id))
            .ToListAsync(ct);

        if (candidates.Count != distinctIds.Count)
        {
            return (false, "包含不存在的标签 ID。");
        }

        foreach (var label in candidates)
        {
            if (label.WorkspaceId != workspaceId || (effectiveSet is not null && label.LabelSetId != effectiveSet.Id))
            {
                return (false, $"标签 '{label.Name}' 不属于当前项目生效的标签集模板。");
            }
        }

        var byId = candidates.ToDictionary(l => l.Id);
        var resolved = new List<TaskLabel>();
        foreach (var id in distinctIds)
        {
            var label = byId[id];
            if (!string.IsNullOrWhiteSpace(label.GroupKey))
            {
                resolved.RemoveAll(existing =>
                    string.Equals(existing.GroupKey, label.GroupKey, StringComparison.OrdinalIgnoreCase));
            }
            resolved.Add(label);
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var label in resolved)
        {
            db.TaskItemLabels.Add(new TaskItemLabel
            {
                TaskItemId = task.Id,
                LabelId = label.Id,
                CreatedAt = now
            });
        }

        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> UpdateTaskLabelsAsync(
        TaskItem task,
        Guid workspaceId,
        IReadOnlyList<Guid>? setLabelIds,
        IReadOnlyList<Guid>? addLabelIds,
        IReadOnlyList<Guid>? removeLabelIds,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        if (setLabelIds is null && addLabelIds is null && removeLabelIds is null)
        {
            return (true, null);
        }

        var existingLinks = (await db.TaskItemLabels
            .Include(tl => tl.Label)
            .Where(tl => tl.TaskItemId == task.Id)
            .ToListAsync(ct))
            .Where(tl => db.Entry(tl).State != EntityState.Deleted)
            .ToList();

        var oldNames = existingLinks
            .Where(tl => tl.Label is not null)
            .OrderBy(tl => tl.Label!.SortOrder)
            .ThenBy(tl => tl.Label!.Name, StringComparer.Ordinal)
            .Select(tl => tl.Label!.Name)
            .ToList();

        var referencedIds = new HashSet<Guid>();
        if (setLabelIds is not null) referencedIds.UnionWith(setLabelIds);
        if (addLabelIds is not null) referencedIds.UnionWith(addLabelIds);

        Dictionary<Guid, TaskLabel> resolvedLookup = [];
        if (referencedIds.Count > 0)
        {
            var effectiveSet = await labelSetService.ResolveProjectLabelSetAsync(task.ProjectId, ct);
            var fetched = await db.TaskLabels
                .AsNoTracking()
                .Where(l => referencedIds.Contains(l.Id))
                .ToListAsync(ct);

            if (fetched.Count != referencedIds.Count)
            {
                return (false, "包含不存在的标签 ID。");
            }

            foreach (var label in fetched)
            {
                if (label.WorkspaceId != workspaceId || (effectiveSet is not null && label.LabelSetId != effectiveSet.Id))
                {
                    return (false, $"标签 '{label.Name}' 不属于当前项目生效的标签集模板。");
                }
            }

            resolvedLookup = fetched.ToDictionary(l => l.Id);
        }

        var desired = new List<TaskLabel>();
        if (setLabelIds is not null)
        {
            foreach (var id in setLabelIds.Distinct())
            {
                var label = resolvedLookup[id];
                if (!string.IsNullOrWhiteSpace(label.GroupKey))
                {
                    desired.RemoveAll(x => string.Equals(x.GroupKey, label.GroupKey, StringComparison.OrdinalIgnoreCase));
                }
                desired.Add(label);
            }
        }
        else
        {
            desired.AddRange(existingLinks.Where(tl => tl.Label is not null).Select(tl => tl.Label!));
        }

        if (removeLabelIds is { Count: > 0 })
        {
            var removeSet = removeLabelIds.ToHashSet();
            desired.RemoveAll(x => removeSet.Contains(x.Id));
        }

        if (addLabelIds is { Count: > 0 })
        {
            foreach (var id in addLabelIds.Distinct())
            {
                var label = resolvedLookup[id];
                if (!string.IsNullOrWhiteSpace(label.GroupKey))
                {
                    desired.RemoveAll(x =>
                        x.Id != label.Id &&
                        string.Equals(x.GroupKey, label.GroupKey, StringComparison.OrdinalIgnoreCase));
                }

                if (desired.All(x => x.Id != label.Id))
                {
                    desired.Add(label);
                }
            }
        }

        var existingIdSet = existingLinks.Select(tl => tl.LabelId).ToHashSet();
        var desiredIdSet = desired.Select(l => l.Id).ToHashSet();

        if (existingIdSet.SetEquals(desiredIdSet))
        {
            return (true, null);
        }

        foreach (var link in existingLinks.Where(tl => !desiredIdSet.Contains(tl.LabelId)))
        {
            db.TaskItemLabels.Remove(link);
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var label in desired.Where(l => !existingIdSet.Contains(l.Id)))
        {
            db.TaskItemLabels.Add(new TaskItemLabel
            {
                TaskItemId = task.Id,
                LabelId = label.Id,
                CreatedAt = now
            });
        }

        var newNames = desired
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Name, StringComparer.Ordinal)
            .Select(l => l.Name)
            .ToList();

        db.TaskActivities.Add(new TaskActivity
        {
            TaskId = task.Id,
            ActorPrincipalId = actorPrincipalId,
            Action = "LABELS_CHANGED",
            Field = "labels",
            OldValue = oldNames.Count == 0 ? null : string.Join(", ", oldNames),
            NewValue = newNames.Count == 0 ? null : string.Join(", ", newNames)
        });

        return (true, null);
    }

    public async Task CleanupForeignProjectLabelsOnMoveAsync(
        TaskItem task,
        Guid targetProjectId,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        var targetSet = await labelSetService.ResolveProjectLabelSetAsync(targetProjectId, ct);
        if (targetSet is null)
        {
            return;
        }

        var existingLinks = (await db.TaskItemLabels
            .Include(tl => tl.Label)
            .Where(tl => tl.TaskItemId == task.Id)
            .ToListAsync(ct))
            .Where(tl => db.Entry(tl).State != EntityState.Deleted)
            .ToList();

        var staleLinks = existingLinks
            .Where(tl => tl.Label is not null && tl.Label.LabelSetId != targetSet.Id)
            .ToList();

        if (staleLinks.Count == 0)
        {
            return;
        }

        var oldNames = existingLinks
            .Where(tl => tl.Label is not null)
            .OrderBy(tl => tl.Label!.SortOrder)
            .ThenBy(tl => tl.Label!.Name, StringComparer.Ordinal)
            .Select(tl => tl.Label!.Name)
            .ToList();

        var targetByName = targetSet.Labels
            .ToDictionary(l => l.Name, l => l, StringComparer.OrdinalIgnoreCase);

        var nextLabels = existingLinks
            .Except(staleLinks)
            .Where(tl => tl.Label is not null)
            .Select(tl => tl.Label!)
            .ToList();

        foreach (var stale in staleLinks)
        {
            db.TaskItemLabels.Remove(stale);
            if (stale.Label is not null && targetByName.TryGetValue(stale.Label.Name, out var matched))
            {
                if (!string.IsNullOrWhiteSpace(matched.GroupKey) &&
                    nextLabels.Any(x => string.Equals(x.GroupKey, matched.GroupKey, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                if (nextLabels.All(x => x.Id != matched.Id))
                {
                    nextLabels.Add(matched);
                    db.TaskItemLabels.Add(new TaskItemLabel
                    {
                        TaskItemId = task.Id,
                        LabelId = matched.Id,
                        CreatedAt = DateTimeOffset.UtcNow
                    });
                }
            }
        }

        var newNames = nextLabels
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Name, StringComparer.Ordinal)
            .Select(l => l.Name)
            .ToList();

        db.TaskActivities.Add(new TaskActivity
        {
            TaskId = task.Id,
            ActorPrincipalId = actorPrincipalId,
            Action = "LABELS_CHANGED",
            Field = "labels",
            OldValue = oldNames.Count == 0 ? null : string.Join(", ", oldNames),
            NewValue = newNames.Count == 0 ? null : string.Join(", ", newNames)
        });
    }

    public async Task<LabelOperationResult<IReadOnlyList<TaskLabelResponse>>> ListAsync(
        Guid actorPrincipalId,
        Guid workspaceId,
        Guid? projectId,
        Guid? labelSetId,
        CancellationToken ct = default)
    {
        LabelSet? resolvedSet;
        if (labelSetId.HasValue)
        {
            resolvedSet = await db.LabelSets
                .AsNoTracking()
                .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
                .FirstOrDefaultAsync(ls => ls.Id == labelSetId.Value && ls.WorkspaceId == workspaceId, ct);

            if (resolvedSet is null)
            {
                return LabelOperationResult<IReadOnlyList<TaskLabelResponse>>.Fail(
                    StatusCodes.Status404NotFound, "label_set_not_found", "未找到指定的标签集。");
            }
        }
        else if (projectId.HasValue)
        {
            var project = await db.Projects
                .AsNoTracking()
                .Where(p => p.Id == projectId.Value)
                .Select(p => new { p.Id, p.WorkspaceId })
                .FirstOrDefaultAsync(ct);

            if (project is null || project.WorkspaceId != workspaceId)
            {
                return LabelOperationResult<IReadOnlyList<TaskLabelResponse>>.Fail(
                    StatusCodes.Status404NotFound, "project_not_found", "未找到指定的项目。");
            }

            if (!await projectAccess.HasProjectAccessAsync(actorPrincipalId, projectId.Value, AclRole.Viewer, ct))
            {
                return LabelOperationResult<IReadOnlyList<TaskLabelResponse>>.Forbid();
            }

            resolvedSet = await labelSetService.ResolveProjectLabelSetAsync(projectId.Value, ct);
        }
        else
        {
            resolvedSet = await labelSetService.ResolveWorkspaceDefaultLabelSetAsync(workspaceId, ct);
        }

        if (resolvedSet is null)
        {
            return LabelOperationResult<IReadOnlyList<TaskLabelResponse>>.Ok(Array.Empty<TaskLabelResponse>());
        }

        var items = resolvedSet.Labels
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Name, StringComparer.Ordinal)
            .Select(l => ToResponse(l, resolvedSet.Name))
            .ToList();

        return LabelOperationResult<IReadOnlyList<TaskLabelResponse>>.Ok(items);
    }

    public async Task<LabelOperationResult<TaskLabelResponse>> CreateAsync(
        Guid workspaceId,
        CreateLabelRequest req,
        CancellationToken ct = default)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_name", "标签名称不能为空且长度不能超过 64 个字符。");
        }

        var color = string.IsNullOrWhiteSpace(req.Color) ? "#64748b" : req.Color.Trim();
        if (!IsValidColor(color))
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_color", "标签颜色必须为合法的十六进制色值或语义色名。");
        }

        var description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        if (description is not null && description.Length > 256)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_description", "标签描述长度不能超过 256 个字符。");
        }

        var (groupKeyValid, normalizedGroupKey) = NormalizeGroupKey(req.GroupKey);
        if (!groupKeyValid)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_group_key", "groupKey 仅允许小写字母、数字、连字符或下划线（最多 48 字符）。");
        }

        var groupName = normalizedGroupKey is null || string.IsNullOrWhiteSpace(req.GroupName)
            ? null
            : req.GroupName.Trim();
        if (groupName is not null && groupName.Length > 64)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_group_name", "groupName 长度不能超过 64 个字符。");
        }

        LabelSet? targetSet;
        if (req.LabelSetId.HasValue)
        {
            targetSet = await db.LabelSets
                .AsNoTracking()
                .FirstOrDefaultAsync(ls => ls.Id == req.LabelSetId.Value && ls.WorkspaceId == workspaceId, ct);
            if (targetSet is null)
            {
                return LabelOperationResult<TaskLabelResponse>.Fail(
                    StatusCodes.Status404NotFound, "label_set_not_found", "未找到指定的标签集。");
            }
        }
        else
        {
            targetSet = await labelSetService.ResolveWorkspaceDefaultLabelSetAsync(workspaceId, ct);
            if (targetSet is null)
            {
                targetSet = await LabelSetService.EnsureDefaultLabelSetAsync(db, workspaceId, timeProvider.GetUtcNow(), ct);
                await db.SaveChangesAsync(ct);
            }
        }

        var lowerName = name.ToLowerInvariant();
        if (await db.TaskLabels.AnyAsync(l => l.LabelSetId == targetSet.Id && l.Name.ToLower() == lowerName, ct))
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status409Conflict, "label_already_exists", $"标签集「{targetSet.Name}」中已存在名为 '{name}' 的标签。");
        }

        var now = timeProvider.GetUtcNow();
        var entity = new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = targetSet.Id,
            Name = name,
            Color = color,
            Description = description,
            GroupKey = normalizedGroupKey,
            GroupName = groupName,
            SortOrder = req.SortOrder,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.TaskLabels.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status409Conflict, "label_already_exists", $"标签集「{targetSet.Name}」中已存在名为 '{name}' 的标签。");
        }

        return LabelOperationResult<TaskLabelResponse>.Ok(ToResponse(entity, targetSet.Name), StatusCodes.Status201Created);
    }

    public async Task<LabelOperationResult<TaskLabelResponse>> UpdateAsync(
        Guid actorPrincipalId,
        Guid labelId,
        UpdateLabelRequest req,
        CancellationToken ct = default)
    {
        var entity = await db.TaskLabels
            .Include(l => l.LabelSet)
            .FirstOrDefaultAsync(l => l.Id == labelId, ct);
        if (entity is null)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status404NotFound, "label_not_found", "未找到指定的标签。");
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(actorPrincipalId, entity.WorkspaceId, WorkspaceRole.Admin, ct))
        {
            return LabelOperationResult<TaskLabelResponse>.Forbid();
        }

        if (req.Name is not null)
        {
            var nextName = req.Name.Trim();
            if (string.IsNullOrWhiteSpace(nextName) || nextName.Length > 64)
            {
                return LabelOperationResult<TaskLabelResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_name", "标签名称不能为空且长度不能超过 64 个字符。");
            }

            var lowerName = nextName.ToLowerInvariant();
            if (await db.TaskLabels.AnyAsync(l => l.Id != entity.Id && l.LabelSetId == entity.LabelSetId && l.Name.ToLower() == lowerName, ct))
            {
                return LabelOperationResult<TaskLabelResponse>.Fail(
                    StatusCodes.Status409Conflict, "label_already_exists", $"同一标签集内已存在名为 '{nextName}' 的标签。");
            }

            entity.Name = nextName;
        }

        if (req.Color is not null)
        {
            var nextColor = req.Color.Trim();
            if (!IsValidColor(nextColor))
            {
                return LabelOperationResult<TaskLabelResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_color", "标签颜色必须为合法的十六进制色值或语义色名。");
            }
            entity.Color = nextColor;
        }

        if (req.ClearDescription)
        {
            entity.Description = null;
        }
        else if (req.Description is not null)
        {
            var nextDesc = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
            if (nextDesc is not null && nextDesc.Length > 256)
            {
                return LabelOperationResult<TaskLabelResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_description", "标签描述长度不能超过 256 个字符。");
            }
            entity.Description = nextDesc;
        }

        if (req.ClearGroup)
        {
            entity.GroupKey = null;
            entity.GroupName = null;
        }
        else
        {
            if (req.GroupKey is not null)
            {
                var (valid, normalized) = NormalizeGroupKey(req.GroupKey);
                if (!valid)
                {
                    return LabelOperationResult<TaskLabelResponse>.Fail(
                        StatusCodes.Status400BadRequest, "invalid_group_key", "groupKey 仅允许小写字母、数字、连字符或下划线（最多 48 字符）。");
                }
                entity.GroupKey = normalized;
                if (normalized is null)
                {
                    entity.GroupName = null;
                }
            }

            if (req.GroupName is not null)
            {
                var nextGroupName = string.IsNullOrWhiteSpace(req.GroupName) ? null : req.GroupName.Trim();
                if (nextGroupName is not null && nextGroupName.Length > 64)
                {
                    return LabelOperationResult<TaskLabelResponse>.Fail(
                        StatusCodes.Status400BadRequest, "invalid_group_name", "groupName 长度不能超过 64 个字符。");
                }
                entity.GroupName = entity.GroupKey is null ? null : nextGroupName;
            }
        }

        if (req.SortOrder.HasValue)
        {
            entity.SortOrder = req.SortOrder.Value;
        }

        entity.UpdatedAt = timeProvider.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return LabelOperationResult<TaskLabelResponse>.Fail(
                StatusCodes.Status409Conflict, "label_already_exists", $"同一标签集内已存在名为 '{entity.Name}' 的标签。");
        }

        return LabelOperationResult<TaskLabelResponse>.Ok(ToResponse(entity, entity.LabelSet?.Name));
    }

    public async Task<LabelOperationResult<bool>> DeleteAsync(
        Guid actorPrincipalId,
        Guid labelId,
        CancellationToken ct = default)
    {
        var entity = await db.TaskLabels.FirstOrDefaultAsync(l => l.Id == labelId, ct);
        if (entity is null)
        {
            return LabelOperationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "label_not_found", "未找到指定的标签。");
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(actorPrincipalId, entity.WorkspaceId, WorkspaceRole.Admin, ct))
        {
            return LabelOperationResult<bool>.Forbid();
        }

        db.TaskLabels.Remove(entity);
        await db.SaveChangesAsync(ct);
        return LabelOperationResult<bool>.Ok(true, StatusCodes.Status204NoContent);
    }

    [GeneratedRegex(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,47}$")]
    private static partial Regex GroupKeyRegex();
}
