using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed class PermissionSchemeService(
    IssuesDbContext db,
    AuthzAuditWriter auditWriter,
    TimeProvider timeProvider)
{
    private static readonly HashSet<string> ValidRoleKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(AclRole.Viewer),
        nameof(AclRole.Member),
        nameof(AclRole.Admin)
    };

    private static readonly HashSet<string> ValidTaskActorKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Creator",
        "Assignee"
    };

    public async Task<IReadOnlyList<PermissionSchemeResponse>> ListAsync(Guid workspaceId, CancellationToken ct = default)
    {
        var wsDefaultId = await db.Workspaces
            .AsNoTracking()
            .Where(w => w.Id == workspaceId)
            .Select(w => w.DefaultPermissionSchemeId)
            .FirstOrDefaultAsync(ct);

        var schemes = await db.PermissionSchemes
            .AsNoTracking()
            .Include(s => s.Rules)
            .Where(s => s.WorkspaceId == null || s.WorkspaceId == workspaceId)
            .OrderByDescending(s => s.IsSystem)
            .ThenByDescending(s => s.IsDefault)
            .ThenBy(s => s.CreatedAt)
            .ToListAsync(ct);

        var schemeIds = schemes.Select(s => s.Id).ToList();
        var boundCounts = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId && p.PermissionSchemeId != null && schemeIds.Contains(p.PermissionSchemeId.Value))
            .GroupBy(p => p.PermissionSchemeId!.Value)
            .Select(g => new { SchemeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.SchemeId, x => x.Count, ct);

        var groupIds = schemes
            .SelectMany(s => s.Rules)
            .Where(r => r.SubjectType == PermissionSubjectType.Group && r.SubjectPrincipalId.HasValue)
            .Select(r => r.SubjectPrincipalId!.Value)
            .Distinct()
            .ToList();

        var groupNames = groupIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Groups
                .AsNoTracking()
                .Where(g => groupIds.Contains(g.PrincipalId))
                .ToDictionaryAsync(g => g.PrincipalId, g => g.Name, ct);

        return schemes
            .Select(s => ToResponse(s, wsDefaultId, boundCounts.GetValueOrDefault(s.Id, 0), groupNames))
            .ToList();
    }

    public async Task<RbacOperationResult<PermissionSchemeResponse>> CreateAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        CreatePermissionSchemeRequest req,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(400, "invalid_request", "权限方案名称不能为空。");
        }

        var validated = await ValidateAndNormalizeRulesAsync(workspaceId, req.Rules ?? [], ct);
        if (!validated.Succeeded)
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(validated.StatusCode, validated.ErrorCode!, validated.ErrorMessage!);
        }

        var now = timeProvider.GetUtcNow();
        var scheme = new PermissionScheme
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = req.Name.Trim(),
            Description = NormalizeOptional(req.Description),
            IsSystem = false,
            IsDefault = false,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var r in validated.Value!)
        {
            scheme.Rules.Add(new PermissionSchemeRule
            {
                Id = Guid.CreateVersion7(),
                PermissionSchemeId = scheme.Id,
                PermissionKey = r.PermissionKey,
                SubjectType = r.SubjectType,
                SubjectKey = r.SubjectKey,
                SubjectPrincipalId = r.SubjectPrincipalId,
                Effect = r.Effect
            });
        }

        db.PermissionSchemes.Add(scheme);
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "PermissionScheme",
            scheme.Id,
            "scheme.created",
            new { scheme.Name, RuleCount = scheme.Rules.Count },
            ct);

        var detail = await GetSingleResponseAsync(workspaceId, scheme.Id, ct);
        return RbacOperationResult<PermissionSchemeResponse>.Created(detail!);
    }

    public async Task<RbacOperationResult<PermissionSchemeResponse>> CloneAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid sourceSchemeId,
        ClonePermissionSchemeRequest? req,
        CancellationToken ct = default)
    {
        var source = await db.PermissionSchemes
            .AsNoTracking()
            .Include(s => s.Rules)
            .FirstOrDefaultAsync(s => s.Id == sourceSchemeId && (s.WorkspaceId == null || s.WorkspaceId == workspaceId), ct);

        if (source is null)
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(404, "scheme_not_found", "未找到源权限方案。");
        }

        var now = timeProvider.GetUtcNow();
        var clonedName = string.IsNullOrWhiteSpace(req?.Name) ? $"{source.Name}（副本）" : req.Name.Trim();
        var cloned = new PermissionScheme
        {
            Id = Guid.CreateVersion7(),
            WorkspaceId = workspaceId,
            Name = clonedName,
            Description = req?.Description is not null ? NormalizeOptional(req.Description) : source.Description,
            IsSystem = false,
            IsDefault = false,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var r in source.Rules)
        {
            cloned.Rules.Add(new PermissionSchemeRule
            {
                Id = Guid.CreateVersion7(),
                PermissionSchemeId = cloned.Id,
                PermissionKey = r.PermissionKey,
                SubjectType = r.SubjectType,
                SubjectKey = r.SubjectKey,
                SubjectPrincipalId = r.SubjectPrincipalId,
                Effect = r.Effect
            });
        }

        db.PermissionSchemes.Add(cloned);
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "PermissionScheme",
            cloned.Id,
            "scheme.cloned",
            new { SourceSchemeId = source.Id, SourceName = source.Name, cloned.Name },
            ct);

        var detail = await GetSingleResponseAsync(workspaceId, cloned.Id, ct);
        return RbacOperationResult<PermissionSchemeResponse>.Created(detail!);
    }

    public async Task<RbacOperationResult<PermissionSchemeResponse>> UpdateAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid schemeId,
        UpdatePermissionSchemeRequest req,
        CancellationToken ct = default)
    {
        var scheme = await db.PermissionSchemes
            .Include(s => s.Rules)
            .FirstOrDefaultAsync(s => s.Id == schemeId && (s.WorkspaceId == null || s.WorkspaceId == workspaceId), ct);

        if (scheme is null)
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(404, "scheme_not_found", "未找到指定的权限方案。");
        }

        if (scheme.IsSystem)
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(400, "system_scheme_readonly", "系统预设方案为只读模板，请先复制后再自定义修改。");
        }

        if (req.Name is not null)
        {
            if (string.IsNullOrWhiteSpace(req.Name))
            {
                return RbacOperationResult<PermissionSchemeResponse>.Fail(400, "invalid_request", "权限方案名称不能为空。");
            }
            scheme.Name = req.Name.Trim();
        }

        if (req.Description is not null)
        {
            scheme.Description = NormalizeOptional(req.Description);
        }

        if (req.Rules is not null)
        {
            var validated = await ValidateAndNormalizeRulesAsync(workspaceId, req.Rules, ct);
            if (!validated.Succeeded)
            {
                return RbacOperationResult<PermissionSchemeResponse>.Fail(validated.StatusCode, validated.ErrorCode!, validated.ErrorMessage!);
            }

            db.PermissionSchemeRules.RemoveRange(scheme.Rules);
            scheme.Rules.Clear();
            foreach (var r in validated.Value!)
            {
                scheme.Rules.Add(new PermissionSchemeRule
                {
                    Id = Guid.CreateVersion7(),
                    PermissionSchemeId = scheme.Id,
                    PermissionKey = r.PermissionKey,
                    SubjectType = r.SubjectType,
                    SubjectKey = r.SubjectKey,
                    SubjectPrincipalId = r.SubjectPrincipalId,
                    Effect = r.Effect
                });
            }
        }

        scheme.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "PermissionScheme",
            scheme.Id,
            "scheme.updated",
            new { scheme.Name, RuleCount = scheme.Rules.Count },
            ct);

        var detail = await GetSingleResponseAsync(workspaceId, scheme.Id, ct);
        return RbacOperationResult<PermissionSchemeResponse>.Ok(detail!);
    }

    public async Task<RbacOperationResult<bool>> DeleteAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid schemeId,
        CancellationToken ct = default)
    {
        var scheme = await db.PermissionSchemes
            .FirstOrDefaultAsync(s => s.Id == schemeId && (s.WorkspaceId == null || s.WorkspaceId == workspaceId), ct);

        if (scheme is null)
        {
            return RbacOperationResult<bool>.Fail(404, "scheme_not_found", "未找到指定的权限方案。");
        }

        if (scheme.IsSystem)
        {
            return RbacOperationResult<bool>.Fail(400, "system_scheme_readonly", "系统预设方案不允许删除。");
        }

        var isWorkspaceDefault = await db.Workspaces
            .AsNoTracking()
            .AnyAsync(w => w.Id == workspaceId && w.DefaultPermissionSchemeId == scheme.Id, ct);
        if (isWorkspaceDefault)
        {
            return RbacOperationResult<bool>.Fail(409, "scheme_in_use", "该方案当前是工作区默认方案，请先切换默认方案后再删除。");
        }

        var boundCount = await db.Projects
            .AsNoTracking()
            .CountAsync(p => p.PermissionSchemeId == scheme.Id, ct);
        if (boundCount > 0)
        {
            return RbacOperationResult<bool>.Fail(409, "scheme_in_use", $"仍有 {boundCount} 个项目正在绑定该方案，请先解除绑定后再删除。");
        }

        var deletedName = scheme.Name;
        db.PermissionSchemes.Remove(scheme);
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "PermissionScheme",
            schemeId,
            "scheme.deleted",
            new { Name = deletedName },
            ct);

        return RbacOperationResult<bool>.Ok(true);
    }

    public async Task<RbacOperationResult<PermissionSchemeResponse>> SetDefaultAsync(
        Guid workspaceId,
        Guid actorPrincipalId,
        Guid schemeId,
        CancellationToken ct = default)
    {
        var scheme = await db.PermissionSchemes
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == schemeId && (s.WorkspaceId == null || s.WorkspaceId == workspaceId), ct);

        if (scheme is null)
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(404, "scheme_not_found", "未找到指定的权限方案。");
        }

        var ws = await db.Workspaces.FirstOrDefaultAsync(w => w.Id == workspaceId, ct);
        if (ws is null)
        {
            return RbacOperationResult<PermissionSchemeResponse>.Fail(404, "workspace_not_found", "未找到指定的工作空间。");
        }

        ws.DefaultPermissionSchemeId = scheme.Id;
        ws.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        await auditWriter.RecordAsync(
            workspaceId,
            actorPrincipalId,
            "Workspace",
            workspaceId,
            "scheme.default_changed",
            new { SchemeId = scheme.Id, SchemeName = scheme.Name },
            ct);

        var detail = await GetSingleResponseAsync(workspaceId, scheme.Id, ct);
        return RbacOperationResult<PermissionSchemeResponse>.Ok(detail!);
    }

    private async Task<RbacOperationResult<List<NormalizedRule>>> ValidateAndNormalizeRulesAsync(
        Guid workspaceId,
        IReadOnlyList<PermissionSchemeRuleInput> inputs,
        CancellationToken ct)
    {
        var validGroupIds = await db.Groups
            .AsNoTracking()
            .Where(g => g.WorkspaceId == workspaceId)
            .Select(g => g.PrincipalId)
            .ToHashSetAsync(ct);

        var deduped = new Dictionary<(string, PermissionSubjectType, string, Guid?), NormalizedRule>();
        foreach (var raw in inputs)
        {
            var key = raw.PermissionKey?.Trim() ?? string.Empty;
            if (!PermissionCatalog.IsValidProjectPermission(key))
            {
                return RbacOperationResult<List<NormalizedRule>>.Fail(400, "invalid_permission_key", $"无效的项目权限键：{key}");
            }

            string? subjectKey = null;
            Guid? subjectPrincipalId = null;

            switch (raw.SubjectType)
            {
                case PermissionSubjectType.ProjectRole:
                    var roleKey = raw.SubjectKey?.Trim() ?? string.Empty;
                    if (!ValidRoleKeys.Contains(roleKey))
                    {
                        return RbacOperationResult<List<NormalizedRule>>.Fail(400, "invalid_subject", $"无效的项目角色主体：{roleKey}");
                    }
                    subjectKey = Enum.Parse<AclRole>(roleKey, ignoreCase: true).ToString();
                    break;

                case PermissionSubjectType.TaskActor:
                    var actorKey = raw.SubjectKey?.Trim() ?? string.Empty;
                    if (!ValidTaskActorKeys.Contains(actorKey))
                    {
                        return RbacOperationResult<List<NormalizedRule>>.Fail(400, "invalid_subject", $"无效的任务参与身份：{actorKey}");
                    }
                    subjectKey = ValidTaskActorKeys.First(k => string.Equals(k, actorKey, StringComparison.OrdinalIgnoreCase));
                    break;

                case PermissionSubjectType.Group:
                    if (!raw.SubjectPrincipalId.HasValue || !validGroupIds.Contains(raw.SubjectPrincipalId.Value))
                    {
                        return RbacOperationResult<List<NormalizedRule>>.Fail(400, "invalid_subject_group", "规则引用的用户组不存在或不属于当前工作空间。");
                    }
                    subjectPrincipalId = raw.SubjectPrincipalId.Value;
                    break;

                default:
                    return RbacOperationResult<List<NormalizedRule>>.Fail(400, "invalid_subject", "不支持的权限规则主体类型。");
            }

            var tuple = (key, raw.SubjectType, subjectKey ?? string.Empty, subjectPrincipalId);
            deduped[tuple] = new NormalizedRule(key, raw.SubjectType, subjectKey, subjectPrincipalId, raw.Effect);
        }

        return RbacOperationResult<List<NormalizedRule>>.Ok(deduped.Values.ToList());
    }

    private async Task<PermissionSchemeResponse?> GetSingleResponseAsync(Guid workspaceId, Guid schemeId, CancellationToken ct)
    {
        var all = await ListAsync(workspaceId, ct);
        return all.FirstOrDefault(s => s.Id == schemeId);
    }

    private static PermissionSchemeResponse ToResponse(
        PermissionScheme s,
        Guid? wsDefaultId,
        int boundProjectCount,
        IReadOnlyDictionary<Guid, string> groupNames)
    {
        var rules = s.Rules
            .OrderBy(r => r.PermissionKey, StringComparer.Ordinal)
            .ThenBy(r => r.SubjectType)
            .ThenBy(r => r.SubjectKey, StringComparer.Ordinal)
            .Select(r => new PermissionSchemeRuleResponse(
                r.Id,
                r.PermissionKey,
                r.SubjectType,
                r.SubjectKey,
                r.SubjectPrincipalId,
                r.SubjectType == PermissionSubjectType.Group && r.SubjectPrincipalId.HasValue
                    ? groupNames.GetValueOrDefault(r.SubjectPrincipalId.Value)
                    : r.SubjectKey,
                r.Effect))
            .ToList();

        return new PermissionSchemeResponse(
            s.Id,
            s.WorkspaceId,
            s.Key,
            s.Name,
            s.Description,
            s.IsSystem,
            s.IsDefault,
            wsDefaultId.HasValue ? wsDefaultId.Value == s.Id : s.IsDefault,
            boundProjectCount,
            s.CreatedAt,
            s.UpdatedAt,
            rules);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record NormalizedRule(
        string PermissionKey,
        PermissionSubjectType SubjectType,
        string? SubjectKey,
        Guid? SubjectPrincipalId,
        PermissionEffect Effect);
}
