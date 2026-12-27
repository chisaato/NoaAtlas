using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

public sealed record TaskLinkTypeResponse(
    Guid Id,
    string Key,
    string Name,
    string OutwardLabel,
    string InwardLabel,
    TaskLinkSemantics Semantics,
    bool EnforceAcyclic,
    bool IsSystem,
    bool IsEnabled,
    string Color,
    int SortOrder,
    int UsageCount);

public sealed record TaskLinkTypeTemplateEntryResponse(
    string Key,
    string Name,
    string OutwardLabel,
    string InwardLabel,
    TaskLinkSemantics Semantics,
    bool EnforceAcyclic,
    string Color,
    int SortOrder);

public sealed record TaskLinkTypeTemplateResponse(
    string Key,
    string Name,
    string Description,
    IReadOnlyList<TaskLinkTypeTemplateEntryResponse> Items);

public sealed record CreateTaskLinkTypeInput(
    string Key,
    string Name,
    string OutwardLabel,
    string InwardLabel,
    TaskLinkSemantics Semantics,
    bool EnforceAcyclic,
    string? Color,
    int SortOrder,
    bool IsEnabled = true);

public sealed record UpdateTaskLinkTypeInput(
    string? Name,
    string? OutwardLabel,
    string? InwardLabel,
    TaskLinkSemantics? Semantics,
    bool? EnforceAcyclic,
    string? Color,
    int? SortOrder,
    bool? IsEnabled);

public sealed partial class TaskLinkTypesService(IssuesDbContext db, TimeProvider timeProvider)
{
    public static IReadOnlyList<TaskLinkTypeDefinition> CreateDefaultSeedDefinitions() =>
    [
        new()
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000001"),
            Key = "blocks",
            Name = "阻塞",
            OutwardLabel = "阻塞",
            InwardLabel = "依赖于（被阻塞）",
            Semantics = TaskLinkSemantics.Blocking,
            EnforceAcyclic = true,
            IsSystem = true,
            IsEnabled = true,
            Color = "#f59e0b",
            SortOrder = 10
        },
        new()
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000002"),
            Key = "precedes",
            Name = "先后顺序",
            OutwardLabel = "先于（前置）",
            InwardLabel = "后于（后续）",
            Semantics = TaskLinkSemantics.Directed,
            EnforceAcyclic = true,
            IsSystem = false,
            IsEnabled = true,
            Color = "#3b82f6",
            SortOrder = 20
        },
        new()
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000003"),
            Key = "relates_to",
            Name = "关联",
            OutwardLabel = "关联",
            InwardLabel = "关联",
            Semantics = TaskLinkSemantics.Symmetric,
            EnforceAcyclic = false,
            IsSystem = true,
            IsEnabled = true,
            Color = "#64748b",
            SortOrder = 30
        },
        new()
        {
            Id = Guid.Parse("01900000-0000-7000-8000-000000000004"),
            Key = "duplicates",
            Name = "重复",
            OutwardLabel = "重复于",
            InwardLabel = "被重复",
            Semantics = TaskLinkSemantics.Duplicate,
            EnforceAcyclic = false,
            IsSystem = true,
            IsEnabled = true,
            Color = "#8b5cf6",
            SortOrder = 40
        }
    ];

    private static readonly IReadOnlyList<TaskLinkTypeTemplateResponse> Templates =
    [
        new(
            "standard-cn",
            "标准精简（默认）",
            "覆盖硬阻塞、前后依赖、无向关联与重复关系。",
            [
                new("blocks", "阻塞", "阻塞", "依赖于（被阻塞）", TaskLinkSemantics.Blocking, true, "#f59e0b", 10),
                new("precedes", "先后顺序", "先于（前置）", "后于（后续）", TaskLinkSemantics.Directed, true, "#3b82f6", 20),
                new("relates_to", "关联", "关联", "关联", TaskLinkSemantics.Symmetric, false, "#64748b", 30),
                new("duplicates", "重复", "重复于", "被重复", TaskLinkSemantics.Duplicate, false, "#8b5cf6", 40)
            ]),
        new(
            "software-eng",
            "软件研发（Jira 经典）",
            "适合研发流程，包含阻塞、前后置、因果、实现、派生、重复与关联。",
            [
                new("blocks", "阻塞", "阻塞", "被阻塞于", TaskLinkSemantics.Blocking, true, "#f59e0b", 10),
                new("precedes", "前后置", "前置任务", "后续任务", TaskLinkSemantics.Directed, true, "#3b82f6", 20),
                new("causes", "因果", "导致", "由…导致", TaskLinkSemantics.Directed, true, "#ef4444", 30),
                new("implements", "实现", "实现", "被实现于", TaskLinkSemantics.Directed, true, "#10b981", 40),
                new("clones", "派生", "派生自", "派生出", TaskLinkSemantics.Directed, true, "#06b6d4", 50),
                new("duplicates", "重复", "重复于", "被重复", TaskLinkSemantics.Duplicate, false, "#8b5cf6", 60),
                new("relates_to", "相关联", "相关联", "相关联", TaskLinkSemantics.Symmetric, false, "#64748b", 70)
            ]),
        new(
            "product-minimal",
            "轻量协作（Linear 风格）",
            "仅保留阻塞、重复与关联三类核心关系。",
            [
                new("blocks", "阻塞", "阻塞", "依赖于", TaskLinkSemantics.Blocking, true, "#f59e0b", 10),
                new("duplicates", "重复", "重复于", "被重复", TaskLinkSemantics.Duplicate, false, "#8b5cf6", 20),
                new("relates_to", "关联", "关联", "关联", TaskLinkSemantics.Symmetric, false, "#64748b", 30)
            ]),
        new(
            "english-jira",
            "Jira English Classic",
            "English phrasing for international teams.",
            [
                new("blocks", "Blocks", "blocks", "is blocked by", TaskLinkSemantics.Blocking, true, "#f59e0b", 10),
                new("precedes", "Precedes", "precedes", "follows", TaskLinkSemantics.Directed, true, "#3b82f6", 20),
                new("causes", "Causes", "causes", "is caused by", TaskLinkSemantics.Directed, true, "#ef4444", 30),
                new("duplicates", "Duplicates", "duplicates", "is duplicated by", TaskLinkSemantics.Duplicate, false, "#8b5cf6", 40),
                new("relates_to", "Relates to", "relates to", "relates to", TaskLinkSemantics.Symmetric, false, "#64748b", 50)
            ])
    ];

    public static bool IsSystemKey(string key) =>
        key is "blocks" or "relates_to" or "duplicates";

    public static TaskLinkType MapLegacyLinkType(TaskLinkSemantics semantics) => semantics switch
    {
        TaskLinkSemantics.Blocking => TaskLinkType.Blocks,
        TaskLinkSemantics.Duplicate => TaskLinkType.Duplicates,
        _ => TaskLinkType.RelatesTo
    };

    public static string MapLegacyLinkTypeKey(TaskLinkType legacyType) => legacyType switch
    {
        TaskLinkType.Blocks => "blocks",
        TaskLinkType.Duplicates => "duplicates",
        _ => "relates_to"
    };

    public static string NormalizeKey(string raw) =>
        raw.Trim().ToLowerInvariant().Replace('-', '_');

    [GeneratedRegex("^[a-z][a-z0-9_]{1,47}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorPattern();

    private static (bool Ok, string? Value, string? Error) ValidateLabel(string? raw, string fieldName)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return (false, null, $"{fieldName}不能为空。");
        }
        if (trimmed.Length > 64)
        {
            return (false, null, $"{fieldName}长度不能超过 64 个字符。");
        }
        return (true, trimmed, null);
    }

    private static (bool Ok, string? Value, string? Error) ValidateColor(string? raw, bool defaultWhenEmpty)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return defaultWhenEmpty ? (true, "#64748b", null) : (true, null, null);
        }
        var trimmed = raw.Trim();
        if (!ColorPattern().IsMatch(trimmed))
        {
            return (false, null, "颜色必须为 6 位十六进制格式（例如 #3b82f6）。");
        }
        return (true, trimmed, null);
    }

    public IReadOnlyList<TaskLinkTypeTemplateResponse> GetTemplates() => Templates;

    public async Task<IReadOnlyList<TaskLinkTypeResponse>> ListAsync(
        bool includeDisabled,
        bool includeUsageCount = true,
        CancellationToken ct = default)
    {
        var query = db.TaskLinkTypes.AsNoTracking();
        if (!includeDisabled)
        {
            query = query.Where(t => t.IsEnabled);
        }

        var items = await query
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Key)
            .ToListAsync(ct);

        if (!includeUsageCount)
        {
            return items
                .Select(t => ToResponse(t, 0))
                .ToArray();
        }

        var usageCounts = await db.TaskLinks
            .AsNoTracking()
            .GroupBy(l => l.LinkTypeDefinitionId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);

        return items
            .Select(t => ToResponse(t, usageCounts.GetValueOrDefault(t.Id)))
            .ToArray();
    }

    public async Task<(bool Ok, string? Code, string? Error, IReadOnlyList<TaskLinkTypeResponse>? Items)> ApplyTemplateAsync(
        string templateKey,
        bool disableOthers,
        CancellationToken ct = default)
    {
        var normalizedTemplateKey = templateKey.Trim().ToLowerInvariant();
        var template = Templates.FirstOrDefault(t => string.Equals(t.Key, normalizedTemplateKey, StringComparison.OrdinalIgnoreCase));
        if (template is null)
        {
            return (false, "template_not_found", $"未找到模板 '{templateKey}'。", null);
        }

        var now = timeProvider.GetUtcNow();
        var existingByKey = await db.TaskLinkTypes.ToDictionaryAsync(x => x.Key, StringComparer.Ordinal, ct);
        var usedTypeIds = await db.TaskLinks
            .AsNoTracking()
            .Select(l => l.LinkTypeDefinitionId)
            .Distinct()
            .ToHashSetAsync(ct);
        var templateKeys = template.Items.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var entry in template.Items)
        {
            var effectiveAcyclic = NormalizeEnforceAcyclic(entry.Semantics, entry.EnforceAcyclic);

            if (existingByKey.TryGetValue(entry.Key, out var existing))
            {
                existing.Name = entry.Name;
                existing.OutwardLabel = entry.OutwardLabel;
                existing.Color = entry.Color;
                existing.SortOrder = entry.SortOrder;
                existing.IsEnabled = true;

                // 系统类型与已被历史连线引用的类型均锁定核心语义
                if (!existing.IsSystem && !usedTypeIds.Contains(existing.Id))
                {
                    existing.Semantics = entry.Semantics;
                    existing.EnforceAcyclic = effectiveAcyclic;
                }
                else
                {
                    var nextAcyclic = NormalizeEnforceAcyclic(existing.Semantics, entry.EnforceAcyclic);
                    if (existing.Semantics == TaskLinkSemantics.Directed && !existing.EnforceAcyclic && nextAcyclic)
                    {
                        var hasCycle = await TaskLinkService.HasExistingCycleForLinkTypeAsync(db, existing.Id, ct);
                        nextAcyclic = !hasCycle;
                    }
                    existing.EnforceAcyclic = nextAcyclic;
                }

                existing.InwardLabel = existing.Semantics == TaskLinkSemantics.Symmetric
                    ? entry.OutwardLabel
                    : entry.InwardLabel;
                existing.UpdatedAt = now;
            }
            else
            {
                var effectiveInward = entry.Semantics == TaskLinkSemantics.Symmetric ? entry.OutwardLabel : entry.InwardLabel;
                db.TaskLinkTypes.Add(new TaskLinkTypeDefinition
                {
                    Id = Guid.CreateVersion7(),
                    Key = entry.Key,
                    Name = entry.Name,
                    OutwardLabel = entry.OutwardLabel,
                    InwardLabel = effectiveInward,
                    Semantics = entry.Semantics,
                    EnforceAcyclic = effectiveAcyclic,
                    IsSystem = IsSystemKey(entry.Key),
                    IsEnabled = true,
                    Color = entry.Color,
                    SortOrder = entry.SortOrder,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
        }

        if (disableOthers)
        {
            foreach (var item in existingByKey.Values)
            {
                if (!templateKeys.Contains(item.Key) && item.IsEnabled)
                {
                    item.IsEnabled = false;
                    item.UpdatedAt = now;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        var updated = await ListAsync(includeDisabled: true, includeUsageCount: true, ct);
        return (true, null, null, updated);
    }

    public async Task<(bool Ok, string? Code, string? Error, TaskLinkTypeResponse? Item)> CreateAsync(
        CreateTaskLinkTypeInput input,
        CancellationToken ct = default)
    {
        var key = NormalizeKey(input.Key ?? string.Empty);
        if (!KeyPattern().IsMatch(key))
        {
            return (false, "invalid_key", "Key 需以小写字母开头，仅含小写字母、数字和下划线，长度 2–48。", null);
        }

        var nameCheck = ValidateLabel(input.Name, "名称");
        if (!nameCheck.Ok)
        {
            return (false, "invalid_label", nameCheck.Error, null);
        }

        var outwardCheck = ValidateLabel(input.OutwardLabel, "正向表述");
        if (!outwardCheck.Ok)
        {
            return (false, "invalid_label", outwardCheck.Error, null);
        }

        string inward;
        if (input.Semantics == TaskLinkSemantics.Symmetric)
        {
            inward = outwardCheck.Value!;
        }
        else
        {
            var inwardCheck = ValidateLabel(input.InwardLabel, "反向表述");
            if (!inwardCheck.Ok)
            {
                return (false, "invalid_label", inwardCheck.Error, null);
            }
            inward = inwardCheck.Value!;
        }

        var colorCheck = ValidateColor(input.Color, defaultWhenEmpty: true);
        if (!colorCheck.Ok)
        {
            return (false, "invalid_color", colorCheck.Error, null);
        }

        if (await db.TaskLinkTypes.AnyAsync(x => x.Key == key, ct))
        {
            return (false, "link_type_key_taken", $"关联类型 Key '{key}' 已存在。", null);
        }

        var now = timeProvider.GetUtcNow();
        var entity = new TaskLinkTypeDefinition
        {
            Id = Guid.CreateVersion7(),
            Key = key,
            Name = nameCheck.Value!,
            OutwardLabel = outwardCheck.Value!,
            InwardLabel = inward,
            Semantics = input.Semantics,
            EnforceAcyclic = NormalizeEnforceAcyclic(input.Semantics, input.EnforceAcyclic),
            IsSystem = IsSystemKey(key),
            IsEnabled = input.IsEnabled,
            Color = colorCheck.Value!,
            SortOrder = input.SortOrder,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.TaskLinkTypes.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return (false, "link_type_key_taken", $"关联类型 Key '{key}' 已存在。", null);
        }

        return (true, null, null, ToResponse(entity, 0));
    }

    public async Task<(bool Ok, string? Code, string? Error, TaskLinkTypeResponse? Item)> UpdateAsync(
        Guid id,
        UpdateTaskLinkTypeInput input,
        CancellationToken ct = default)
    {
        var entity = await db.TaskLinkTypes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
        {
            return (false, "link_type_not_found", "未找到指定的任务关联类型。", null);
        }

        if (input.Semantics.HasValue && input.Semantics.Value != entity.Semantics)
        {
            if (entity.IsSystem)
            {
                return (false, "system_link_type_semantics_locked", "系统内置关联类型不允许更改核心语义。", null);
            }

            var hasLinks = await db.TaskLinks.AnyAsync(l => l.LinkTypeDefinitionId == entity.Id, ct);
            if (hasLinks)
            {
                return (false, "link_type_in_use", "该关联类型已被历史连线引用，不能更改核心语义。", null);
            }

            entity.Semantics = input.Semantics.Value;
        }

        if (input.Name is not null)
        {
            var check = ValidateLabel(input.Name, "名称");
            if (!check.Ok)
            {
                return (false, "invalid_label", check.Error, null);
            }
            entity.Name = check.Value!;
        }

        if (input.OutwardLabel is not null)
        {
            var check = ValidateLabel(input.OutwardLabel, "正向表述");
            if (!check.Ok)
            {
                return (false, "invalid_label", check.Error, null);
            }
            entity.OutwardLabel = check.Value!;
        }

        if (entity.Semantics == TaskLinkSemantics.Symmetric)
        {
            entity.InwardLabel = entity.OutwardLabel;
        }
        else if (input.InwardLabel is not null)
        {
            var check = ValidateLabel(input.InwardLabel, "反向表述");
            if (!check.Ok)
            {
                return (false, "invalid_label", check.Error, null);
            }
            entity.InwardLabel = check.Value!;
        }

        var nextEnforceAcyclic = NormalizeEnforceAcyclic(
            entity.Semantics,
            input.EnforceAcyclic ?? entity.EnforceAcyclic);

        if (entity.Semantics == TaskLinkSemantics.Directed && !entity.EnforceAcyclic && nextEnforceAcyclic)
        {
            var hasCycle = await TaskLinkService.HasExistingCycleForLinkTypeAsync(db, entity.Id, ct);
            if (hasCycle)
            {
                return (false, "existing_cycle_detected", "该关联类型的存量连线中已存在闭环，无法开启防成环校验，请先解除环路。", null);
            }
        }

        entity.EnforceAcyclic = nextEnforceAcyclic;

        if (input.Color is not null && !string.IsNullOrWhiteSpace(input.Color))
        {
            var colorCheck = ValidateColor(input.Color, defaultWhenEmpty: false);
            if (!colorCheck.Ok)
            {
                return (false, "invalid_color", colorCheck.Error, null);
            }
            entity.Color = colorCheck.Value!;
        }

        if (input.SortOrder.HasValue)
        {
            entity.SortOrder = input.SortOrder.Value;
        }

        if (input.IsEnabled.HasValue)
        {
            entity.IsEnabled = input.IsEnabled.Value;
        }

        entity.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var usageCount = await db.TaskLinks.CountAsync(l => l.LinkTypeDefinitionId == entity.Id, ct);
        return (true, null, null, ToResponse(entity, usageCount));
    }

    public async Task<(bool Ok, string? Code, string? Error)> DeleteAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var entity = await db.TaskLinkTypes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (entity is null)
        {
            return (false, "link_type_not_found", "未找到指定的任务关联类型。");
        }

        if (entity.IsSystem)
        {
            return (false, "system_link_type_protected", "系统内置关联类型不允许删除，可选择停用或编辑文案。");
        }

        var inUse = await db.TaskLinks.AnyAsync(l => l.LinkTypeDefinitionId == entity.Id, ct);
        if (inUse)
        {
            return (false, "link_type_in_use", "该关联类型已有任务连线引用，请先解除相关连线或将其停用。");
        }

        db.TaskLinkTypes.Remove(entity);
        await db.SaveChangesAsync(ct);
        return (true, null, null);
    }

    private static bool NormalizeEnforceAcyclic(TaskLinkSemantics semantics, bool requested) => semantics switch
    {
        TaskLinkSemantics.Blocking => true,
        TaskLinkSemantics.Symmetric => false,
        TaskLinkSemantics.Duplicate => false,
        _ => requested
    };

    private static TaskLinkTypeResponse ToResponse(TaskLinkTypeDefinition item, int usageCount) => new(
        item.Id,
        item.Key,
        item.Name,
        item.OutwardLabel,
        item.InwardLabel,
        item.Semantics,
        item.EnforceAcyclic,
        item.IsSystem,
        item.IsEnabled,
        item.Color,
        item.SortOrder,
        usageCount);
}
