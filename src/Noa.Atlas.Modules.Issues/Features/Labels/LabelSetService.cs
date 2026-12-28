using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

public sealed record LabelSetResponse(
    Guid Id,
    Guid WorkspaceId,
    string Name,
    string? Description,
    bool IsDefault,
    int UsageCount,
    IReadOnlyList<TaskLabelResponse> Labels,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateLabelSetRequest(
    string Name,
    string? Description = null);

public sealed record CloneLabelSetRequest(
    string? Name = null,
    string? Description = null);

public sealed record UpdateLabelSetRequest(
    string? Name = null,
    string? Description = null,
    bool ClearDescription = false);

public sealed record LabelSetOperationResult<T>(
    int StatusCode,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public bool Succeeded => ErrorCode is null;
    public static LabelSetOperationResult<T> Ok(T value, int statusCode = StatusCodes.Status200OK) => new(statusCode, value);
    public static LabelSetOperationResult<T> Fail(int statusCode, string code, string message) => new(statusCode, default, code, message);
}

public sealed class LabelSetService(IssuesDbContext db, TimeProvider timeProvider)
{
    public const string DefaultSetName = "默认标签集";

    public static async Task<LabelSet> EnsureDefaultLabelSetAsync(
        IssuesDbContext db,
        Guid workspaceId,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        var local = db.LabelSets.Local.FirstOrDefault(s => s.WorkspaceId == workspaceId && s.IsDefault);
        if (local is not null)
        {
            return local;
        }

        var existing = await db.LabelSets
            .FirstOrDefaultAsync(s => s.WorkspaceId == workspaceId && s.IsDefault, ct);
        if (existing is not null)
        {
            return existing;
        }

        var defaultSet = new LabelSet
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = DefaultSetName,
            Description = "工作区默认标签集（含类型互斥组与常用分诊标签）",
            IsDefault = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.LabelSets.Add(defaultSet);
        db.TaskLabels.AddRange(TaskLabelsService.CreateDefaultSeedLabels(workspaceId, defaultSet.Id, now));
        return defaultSet;
    }

    public static LabelSet EnsureDefaultLabelSetSync(
        IssuesDbContext db,
        Guid workspaceId,
        DateTimeOffset now)
    {
        var local = db.LabelSets.Local.FirstOrDefault(s => s.WorkspaceId == workspaceId && s.IsDefault);
        if (local is not null)
        {
            return local;
        }

        var existing = db.LabelSets
            .FirstOrDefault(s => s.WorkspaceId == workspaceId && s.IsDefault);
        if (existing is not null)
        {
            return existing;
        }

        var defaultSet = new LabelSet
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = DefaultSetName,
            Description = "工作区默认标签集（含类型互斥组与常用分诊标签）",
            IsDefault = true,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.LabelSets.Add(defaultSet);
        db.TaskLabels.AddRange(TaskLabelsService.CreateDefaultSeedLabels(workspaceId, defaultSet.Id, now));
        return defaultSet;
    }

    public async Task<LabelSet?> ResolveProjectLabelSetAsync(Guid projectId, CancellationToken ct = default)
    {
        var workspaceId = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.WorkspaceId)
            .FirstOrDefaultAsync(ct);

        if (!workspaceId.HasValue)
        {
            return null;
        }

        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId.Value)
            .Select(p => new { p.Id, p.ParentId, p.LabelSetId })
            .ToListAsync(ct);

        var map = projects.ToDictionary(p => p.Id);
        Guid? cursor = projectId;
        var visited = new HashSet<Guid>();

        while (cursor.HasValue && map.TryGetValue(cursor.Value, out var node) && visited.Add(node.Id))
        {
            if (node.LabelSetId.HasValue)
            {
                var found = await db.LabelSets
                    .AsNoTracking()
                    .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
                    .FirstOrDefaultAsync(ls => ls.Id == node.LabelSetId.Value, ct);
                if (found is not null)
                {
                    return found;
                }
            }

            cursor = node.ParentId;
        }

        return await ResolveWorkspaceDefaultLabelSetAsync(workspaceId.Value, ct);
    }

    public async Task<Dictionary<Guid, Guid?>> ResolveProjectLabelSetIdsForWorkspaceAsync(
        Guid workspaceId,
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default)
    {
        if (projectIds.Count == 0)
        {
            return new Dictionary<Guid, Guid?>();
        }

        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId)
            .Select(p => new { p.Id, p.ParentId, p.LabelSetId })
            .ToListAsync(ct);

        var defaultSetId = await db.LabelSets
            .AsNoTracking()
            .Where(ls => ls.WorkspaceId == workspaceId)
            .OrderByDescending(ls => ls.IsDefault)
            .ThenBy(ls => ls.CreatedAt)
            .Select(ls => (Guid?)ls.Id)
            .FirstOrDefaultAsync(ct);

        var validSetIds = (await db.LabelSets
            .AsNoTracking()
            .Where(ls => ls.WorkspaceId == workspaceId)
            .Select(ls => ls.Id)
            .ToListAsync(ct))
            .ToHashSet();

        var map = projects.ToDictionary(p => p.Id);
        var result = new Dictionary<Guid, Guid?>(projectIds.Count);

        foreach (var projectId in projectIds)
        {
            Guid? resolved = null;
            Guid? cursor = projectId;
            var visited = new HashSet<Guid>();

            while (cursor.HasValue && map.TryGetValue(cursor.Value, out var node) && visited.Add(node.Id))
            {
                if (node.LabelSetId.HasValue && validSetIds.Contains(node.LabelSetId.Value))
                {
                    resolved = node.LabelSetId.Value;
                    break;
                }

                cursor = node.ParentId;
            }

            result[projectId] = resolved ?? defaultSetId;
        }

        return result;
    }

    public async Task<LabelSet?> ResolveWorkspaceDefaultLabelSetAsync(Guid workspaceId, CancellationToken ct = default)
    {
        return await db.LabelSets
            .AsNoTracking()
            .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
            .Where(ls => ls.WorkspaceId == workspaceId)
            .OrderByDescending(ls => ls.IsDefault)
            .ThenBy(ls => ls.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<LabelSetResponse>> ListAsync(Guid workspaceId, CancellationToken ct = default)
    {
        var sets = await db.LabelSets
            .AsNoTracking()
            .Where(ls => ls.WorkspaceId == workspaceId)
            .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
            .OrderByDescending(ls => ls.IsDefault)
            .ThenBy(ls => ls.CreatedAt)
            .ToListAsync(ct);

        var usageBySet = (await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId && p.LabelSetId != null)
            .GroupBy(p => p.LabelSetId!.Value)
            .Select(g => new { LabelSetId = g.Key, Count = g.Count() })
            .ToListAsync(ct))
            .ToDictionary(x => x.LabelSetId, x => x.Count);

        return sets
            .Select(ls => ToResponse(ls, usageBySet.GetValueOrDefault(ls.Id, 0)))
            .ToList();
    }

    public async Task<LabelSetOperationResult<LabelSetResponse>> CreateAsync(
        Guid workspaceId,
        CreateLabelSetRequest req,
        CancellationToken ct = default)
    {
        var name = req.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64)
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_name", "标签集名称不能为空且长度不能超过 64 个字符。");
        }

        var desc = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
        if (desc is not null && desc.Length > 256)
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status400BadRequest, "invalid_description", "标签集描述长度不能超过 256 个字符。");
        }

        var lower = name.ToLowerInvariant();
        if (await db.LabelSets.AnyAsync(ls => ls.WorkspaceId == workspaceId && ls.Name.ToLower() == lower, ct))
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status409Conflict, "label_set_already_exists", $"工作空间内已存在名为 '{name}' 的标签集。");
        }

        var now = timeProvider.GetUtcNow();
        var hasDefault = await db.LabelSets.AnyAsync(ls => ls.WorkspaceId == workspaceId && ls.IsDefault, ct);
        var entity = new LabelSet
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = name,
            Description = desc,
            IsDefault = !hasDefault,
            CreatedAt = now,
            UpdatedAt = now
        };

        db.LabelSets.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status409Conflict, "label_set_already_exists", $"工作空间内已存在名为 '{name}' 的标签集。");
        }

        return LabelSetOperationResult<LabelSetResponse>.Ok(ToResponse(entity, 0), StatusCodes.Status201Created);
    }

    public async Task<LabelSetOperationResult<LabelSetResponse>> CloneAsync(
        Guid workspaceId,
        Guid sourceId,
        CloneLabelSetRequest? req,
        CancellationToken ct = default)
    {
        var source = await db.LabelSets
            .AsNoTracking()
            .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
            .FirstOrDefaultAsync(ls => ls.Id == sourceId && ls.WorkspaceId == workspaceId, ct);

        if (source is null)
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status404NotFound, "label_set_not_found", "未找到源标签集。");
        }

        var baseName = string.IsNullOrWhiteSpace(req?.Name) ? $"{source.Name}（副本）" : req.Name.Trim();
        if (baseName.Length > 64)
        {
            baseName = baseName[..64];
        }

        var finalName = baseName;
        var suffix = 2;
        while (await db.LabelSets.AnyAsync(ls => ls.WorkspaceId == workspaceId && ls.Name.ToLower() == finalName.ToLower(), ct))
        {
            var tag = $" ({suffix++})";
            finalName = (baseName.Length + tag.Length > 64 ? baseName[..(64 - tag.Length)] : baseName) + tag;
        }

        var now = timeProvider.GetUtcNow();
        var cloned = new LabelSet
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = finalName,
            Description = req?.Description is not null
                ? (string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim())
                : source.Description,
            IsDefault = false,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var l in source.Labels)
        {
            cloned.Labels.Add(new TaskLabel
            {
                Id = Guid.CreateVersion7(),
                WorkspaceId = workspaceId,
                LabelSetId = cloned.Id,
                Name = l.Name,
                Color = l.Color,
                Description = l.Description,
                GroupKey = l.GroupKey,
                GroupName = l.GroupName,
                SortOrder = l.SortOrder,
                CreatedAt = now,
                UpdatedAt = now
            });
        }

        db.LabelSets.Add(cloned);
        await db.SaveChangesAsync(ct);

        return LabelSetOperationResult<LabelSetResponse>.Ok(ToResponse(cloned, 0), StatusCodes.Status201Created);
    }

    public async Task<LabelSetOperationResult<LabelSetResponse>> UpdateAsync(
        Guid workspaceId,
        Guid labelSetId,
        UpdateLabelSetRequest req,
        CancellationToken ct = default)
    {
        var entity = await db.LabelSets
            .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
            .FirstOrDefaultAsync(ls => ls.Id == labelSetId && ls.WorkspaceId == workspaceId, ct);

        if (entity is null)
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status404NotFound, "label_set_not_found", "未找到指定的标签集。");
        }

        if (req.Name is not null)
        {
            var nextName = req.Name.Trim();
            if (string.IsNullOrWhiteSpace(nextName) || nextName.Length > 64)
            {
                return LabelSetOperationResult<LabelSetResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_name", "标签集名称不能为空且长度不能超过 64 个字符。");
            }

            var lower = nextName.ToLowerInvariant();
            if (await db.LabelSets.AnyAsync(ls => ls.Id != entity.Id && ls.WorkspaceId == workspaceId && ls.Name.ToLower() == lower, ct))
            {
                return LabelSetOperationResult<LabelSetResponse>.Fail(
                    StatusCodes.Status409Conflict, "label_set_already_exists", $"工作空间内已存在名为 '{nextName}' 的标签集。");
            }

            entity.Name = nextName;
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
                return LabelSetOperationResult<LabelSetResponse>.Fail(
                    StatusCodes.Status400BadRequest, "invalid_description", "标签集描述长度不能超过 256 个字符。");
            }
            entity.Description = nextDesc;
        }

        entity.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        var usageCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.WorkspaceId == workspaceId && p.LabelSetId == entity.Id, ct);

        return LabelSetOperationResult<LabelSetResponse>.Ok(ToResponse(entity, usageCount));
    }

    public async Task<LabelSetOperationResult<bool>> DeleteAsync(
        Guid workspaceId,
        Guid labelSetId,
        CancellationToken ct = default)
    {
        var entity = await db.LabelSets.FirstOrDefaultAsync(ls => ls.Id == labelSetId && ls.WorkspaceId == workspaceId, ct);
        if (entity is null)
        {
            return LabelSetOperationResult<bool>.Fail(
                StatusCodes.Status404NotFound, "label_set_not_found", "未找到指定的标签集。");
        }

        if (entity.IsDefault)
        {
            return LabelSetOperationResult<bool>.Fail(
                StatusCodes.Status409Conflict, "label_set_in_use", "不能删除工作区默认标签集，请先将其他标签集设为默认。");
        }

        var usageCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.LabelSetId == labelSetId, ct);
        if (usageCount > 0)
        {
            return LabelSetOperationResult<bool>.Fail(
                StatusCodes.Status409Conflict, "label_set_in_use", $"该标签集仍被 {usageCount} 个项目引用，请先将相关项目迁移至其他标签集后再删除。");
        }

        db.LabelSets.Remove(entity);
        await db.SaveChangesAsync(ct);
        return LabelSetOperationResult<bool>.Ok(true, StatusCodes.Status204NoContent);
    }

    public async Task<LabelSetOperationResult<LabelSetResponse>> SetDefaultAsync(
        Guid workspaceId,
        Guid labelSetId,
        CancellationToken ct = default)
    {
        var target = await db.LabelSets
            .Include(ls => ls.Labels.OrderBy(l => l.SortOrder).ThenBy(l => l.Name))
            .FirstOrDefaultAsync(ls => ls.Id == labelSetId && ls.WorkspaceId == workspaceId, ct);

        if (target is null)
        {
            return LabelSetOperationResult<LabelSetResponse>.Fail(
                StatusCodes.Status404NotFound, "label_set_not_found", "未找到指定的标签集。");
        }

        if (!target.IsDefault)
        {
            var now = timeProvider.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var currentDefaults = await db.LabelSets
                .Where(ls => ls.WorkspaceId == workspaceId && ls.IsDefault && ls.Id != target.Id)
                .ToListAsync(ct);

            foreach (var old in currentDefaults)
            {
                old.IsDefault = false;
                old.UpdatedAt = now;
            }
            await db.SaveChangesAsync(ct);

            target.IsDefault = true;
            target.UpdatedAt = now;
            await db.SaveChangesAsync(ct);

            await tx.CommitAsync(ct);
        }

        var usageCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.WorkspaceId == workspaceId && p.LabelSetId == target.Id, ct);

        return LabelSetOperationResult<LabelSetResponse>.Ok(ToResponse(target, usageCount));
    }

    public static LabelSetResponse ToResponse(LabelSet set, int usageCount) =>
        new(
            set.Id,
            set.WorkspaceId,
            set.Name,
            set.Description,
            set.IsDefault,
            usageCount,
            set.Labels
                .OrderBy(l => l.SortOrder)
                .ThenBy(l => l.Name, StringComparer.Ordinal)
                .Select(l => TaskLabelsService.ToResponse(l, set.Name))
                .ToList(),
            set.CreatedAt,
            set.UpdatedAt);
}
