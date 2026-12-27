using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

public sealed record TaskLabelBadgeDto(
    Guid Id,
    string Name,
    string Color,
    string? GroupKey,
    string? GroupName,
    string Scope);

public sealed record TaskLabelResponse(
    Guid Id,
    Guid WorkspaceId,
    Guid? ProjectId,
    string Name,
    string Color,
    string? Description,
    string? GroupKey,
    string? GroupName,
    int SortOrder,
    string Scope,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    Guid? LabelSetId = null,
    string? LabelSetName = null);

public sealed partial class TaskLabelsService(IssuesDbContext db, LabelSetService labelSetService)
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
    [
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "Epic",
            Color = "#8b5cf6",
            Description = "大型特性或跨周期目标",
            GroupKey = "type",
            GroupName = "类型",
            SortOrder = 10,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "Story",
            Color = "#3b82f6",
            Description = "用户故事或可独立交付的需求切片",
            GroupKey = "type",
            GroupName = "类型",
            SortOrder = 20,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "Feature",
            Color = "#10b981",
            Description = "新增功能与产品能力",
            GroupKey = "type",
            GroupName = "类型",
            SortOrder = 30,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "Bug",
            Color = "#ef4444",
            Description = "缺陷与异常修复",
            GroupKey = "type",
            GroupName = "类型",
            SortOrder = 40,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "Chore",
            Color = "#64748b",
            Description = "工程杂项、依赖升级与维护",
            GroupKey = "type",
            GroupName = "类型",
            SortOrder = 50,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "needs-info",
            Color = "#f59e0b",
            Description = "需要补充上下文或澄清需求",
            GroupKey = null,
            GroupName = null,
            SortOrder = 110,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "ready",
            Color = "#14b8a6",
            Description = "已分诊就绪，可直接认领执行",
            GroupKey = null,
            GroupName = null,
            SortOrder = 120,
            CreatedAt = now,
            UpdatedAt = now
        },
        new TaskLabel
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            LabelSetId = labelSetId,
            Name = "tech-debt",
            Color = "#f97316",
            Description = "技术债清理与架构重构",
            GroupKey = null,
            GroupName = null,
            SortOrder = 130,
            CreatedAt = now,
            UpdatedAt = now
        }
    ];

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

    [GeneratedRegex(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,47}$")]
    private static partial Regex GroupKeyRegex();
}
