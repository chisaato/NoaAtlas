using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.StarMap;

namespace Noa.Atlas.Modules.Issues.Features.Jql;

public sealed partial class JqlCompiler(IssuesDbContext db)
{
    public static readonly string[] SupportedFields =
    [
        "project", "key", "number", "title", "text", "status", "category",
        "resolution", "priority", "assignee", "creator", "cycle", "parent",
        "label", "isImplicit", "created", "updated", "closed"
    ];

    public Task<Expression<Func<TaskItem, bool>>> CompileAsync(
        string? jql,
        Guid currentPrincipalId,
        CancellationToken ct = default) =>
        CompileAsync(jql, currentPrincipalId, workspaceId: null, ct);

    public async Task<Expression<Func<TaskItem, bool>>> CompileAsync(
        string? jql,
        Guid currentPrincipalId,
        Guid? workspaceId,
        CancellationToken ct = default)
    {
        var ast = JqlParser.Parse(jql);
        if (ast is null)
        {
            return _ => true;
        }

        var param = Expression.Parameter(typeof(TaskItem), "t");
        var body = await BuildExprAsync(ast, param, currentPrincipalId, workspaceId, ct);
        return Expression.Lambda<Func<TaskItem, bool>>(body, param);
    }

    private async Task<Expression> BuildExprAsync(
        JqlExpr node,
        ParameterExpression param,
        Guid currentPrincipalId,
        Guid? workspaceId,
        CancellationToken ct)
    {
        switch (node)
        {
            case JqlOrExpr orExpr:
                return Expression.OrElse(
                    await BuildExprAsync(orExpr.Left, param, currentPrincipalId, workspaceId, ct),
                    await BuildExprAsync(orExpr.Right, param, currentPrincipalId, workspaceId, ct));

            case JqlAndExpr andExpr:
                return Expression.AndAlso(
                    await BuildExprAsync(andExpr.Left, param, currentPrincipalId, workspaceId, ct),
                    await BuildExprAsync(andExpr.Right, param, currentPrincipalId, workspaceId, ct));

            case JqlNotExpr notExpr:
                return Expression.Not(await BuildExprAsync(notExpr.Inner, param, currentPrincipalId, workspaceId, ct));

            case JqlFunctionPredicateExpr fn:
                return await CompileFunctionPredicateAsync(fn, param, workspaceId, ct);

            case JqlIsEmptyExpr emptyExpr:
                return CompileIsEmpty(emptyExpr, param);

            case JqlInExpr inExpr:
                return await CompileInAsync(inExpr, param, currentPrincipalId, workspaceId, ct);

            case JqlCompareExpr cmpExpr:
                return await CompileCompareAsync(cmpExpr, param, currentPrincipalId, workspaceId, ct);

            default:
                throw new InvalidOperationException("未知的 JQL AST 节点。");
        }
    }

    private async Task<Expression> CompileFunctionPredicateAsync(
        JqlFunctionPredicateExpr fn,
        ParameterExpression param,
        Guid? workspaceId,
        CancellationToken ct)
    {
        var name = fn.Name.ToLowerInvariant();
        switch (name)
        {
            case "isready":
            {
                var blockedTaskIds = await db.TaskLinks
                    .AsNoTracking()
                    .Where(l => l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking &&
                                l.SourceTask!.State!.Category != StateCategory.Closed)
                    .Select(l => l.TargetTaskId)
                    .Distinct()
                    .ToListAsync(ct);

                Expression<Func<TaskItem, bool>> pred = t =>
                    t.State!.Category != StateCategory.Closed &&
                    !blockedTaskIds.Contains(t.Id);
                return Rebind(pred, param);
            }

            case "insubtree":
            {
                if (fn.Args.Count != 1)
                {
                    throw new JqlParseException("inSubtree(projectKey) 需要 1 个参数", fn.Line, fn.Column);
                }
                var key = fn.Args[0].Trim().ToUpperInvariant();
                var projectQuery = db.Projects.AsNoTracking();
                if (workspaceId.HasValue)
                {
                    projectQuery = projectQuery.Where(p => p.WorkspaceId == workspaceId.Value);
                }

                var rootPath = await projectQuery
                    .Where(p => p.KeyPrefix == key || p.Name.ToUpper() == key)
                    .Select(p => p.Path.ToString())
                    .FirstOrDefaultAsync(ct);

                if (rootPath is null)
                {
                    return Expression.Constant(false);
                }

                var allProjects = await projectQuery
                    .Select(p => new { p.Id, Path = p.Path.ToString() })
                    .ToListAsync(ct);

                var subtreeIds = allProjects
                    .Where(p => p.Path == rootPath || p.Path.StartsWith(rootPath + ".", StringComparison.Ordinal))
                    .Select(p => p.Id)
                    .ToHashSet();

                Expression<Func<TaskItem, bool>> pred = t =>
                    subtreeIds.Contains(t.ProjectId) ||
                    t.ProjectLinks.Any(pl => subtreeIds.Contains(pl.ProjectId));
                return Rebind(pred, param);
            }

            case "linkedissues":
            {
                if (fn.Args.Count is < 1 or > 3)
                {
                    throw new JqlParseException("linkedIssues(idOrKey, [linkType], [direction]) 需要 1 至 3 个参数", fn.Line, fn.Column);
                }

                string? explicitDir = null;
                if (fn.Args.Count == 3 && !string.IsNullOrWhiteSpace(fn.Args[2]))
                {
                    var dirArg = fn.Args[2].Trim().ToLowerInvariant();
                    explicitDir = dirArg switch
                    {
                        "outward" => "outward",
                        "inward" => "inward",
                        "any" or "both" => "any",
                        _ => throw new JqlParseException(
                            "linkedIssues() 第 3 个参数 direction 仅支持 outward、inward 或 any",
                            fn.Line, fn.Column)
                    };
                }

                var targetArg = fn.Args[0].Trim().TrimStart('#');
                Guid? seedId = null;
                if (Guid.TryParse(targetArg, out var g))
                {
                    seedId = g;
                }
                else if (long.TryParse(targetArg, out var num))
                {
                    seedId = await db.Tasks.AsNoTracking().Where(t => t.Number == num).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
                }
                else
                {
                    var upper = targetArg.ToUpperInvariant();
                    seedId = await db.Tasks.AsNoTracking().Where(t => t.ShortKey == upper).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct)
                        ?? await db.TaskKeyAliases.AsNoTracking().Where(a => a.OldKey == upper).Select(a => (Guid?)a.TaskId).FirstOrDefaultAsync(ct);
                }

                if (!seedId.HasValue)
                {
                    return Expression.Constant(false);
                }

                var relatedIds = new HashSet<Guid>();
                var hasTypeFilter = fn.Args.Count >= 2 && !string.IsNullOrWhiteSpace(fn.Args[1]);

                if (!hasTypeFilter)
                {
                    var mode = explicitDir ?? "any";
                    var ids = mode switch
                    {
                        "outward" => await db.TaskLinks.AsNoTracking()
                            .Where(l => l.SourceTaskId == seedId.Value)
                            .Select(l => l.TargetTaskId)
                            .Distinct()
                            .ToListAsync(ct),
                        "inward" => await db.TaskLinks.AsNoTracking()
                            .Where(l => l.TargetTaskId == seedId.Value)
                            .Select(l => l.SourceTaskId)
                            .Distinct()
                            .ToListAsync(ct),
                        _ => await db.TaskLinks.AsNoTracking()
                            .Where(l => l.SourceTaskId == seedId.Value || l.TargetTaskId == seedId.Value)
                            .Select(l => l.SourceTaskId == seedId.Value ? l.TargetTaskId : l.SourceTaskId)
                            .Distinct()
                            .ToListAsync(ct)
                    };
                    relatedIds.UnionWith(ids);
                }
                else
                {
                    var rawType = fn.Args[1].Trim();
                    var lowerType = rawType.ToLowerInvariant();
                    var snakeType = lowerType.Replace('-', '_');
                    var compactType = snakeType.Replace("_", "");

                    var (aliasKey, aliasDir) = compactType switch
                    {
                        "blockedby" or "dependson" => ("blocks", "inward"),
                        "followedby" or "follows" => ("precedes", "inward"),
                        "duplicatedby" => ("duplicates", "inward"),
                        "blocks" => ("blocks", "outward"),
                        "precedes" => ("precedes", "outward"),
                        "duplicates" => ("duplicates", "outward"),
                        "relatesto" => ("relates_to", "any"),
                        _ => ((string?)null, (string?)null)
                    };

                    var allLinkTypes = await db.TaskLinkTypes
                        .AsNoTracking()
                        .Select(t => new { t.Id, t.Key, t.Name, t.OutwardLabel, t.InwardLabel, t.Semantics })
                        .ToListAsync(ct);

                    var outwardIds = new HashSet<Guid>();
                    var inwardIds = new HashSet<Guid>();
                    var anyIds = new HashSet<Guid>();

                    static void AddMatch(
                        Guid id,
                        TaskLinkSemantics semantics,
                        string inferredDir,
                        string? dirOverride,
                        HashSet<Guid> outward,
                        HashSet<Guid> inward,
                        HashSet<Guid> any)
                    {
                        if (semantics == TaskLinkSemantics.Symmetric)
                        {
                            any.Add(id);
                            return;
                        }

                        var mode = dirOverride ?? inferredDir;
                        switch (mode)
                        {
                            case "outward":
                                outward.Add(id);
                                break;
                            case "inward":
                                inward.Add(id);
                                break;
                            default:
                                any.Add(id);
                                break;
                        }
                    }

                    if (aliasKey is not null)
                    {
                        var aliasDef = allLinkTypes.FirstOrDefault(t => string.Equals(t.Key, aliasKey, StringComparison.Ordinal));
                        if (aliasDef is not null)
                        {
                            AddMatch(aliasDef.Id, aliasDef.Semantics, aliasDir!, explicitDir, outwardIds, inwardIds, anyIds);
                        }
                    }
                    else
                    {
                        foreach (var def in allLinkTypes)
                        {
                            if (string.Equals(def.Key, snakeType, StringComparison.Ordinal) ||
                                string.Equals(def.Key.Replace("_", ""), compactType, StringComparison.Ordinal))
                            {
                                AddMatch(def.Id, def.Semantics, "outward", explicitDir, outwardIds, inwardIds, anyIds);
                            }
                            else if (string.Equals(def.OutwardLabel.Trim(), rawType, StringComparison.OrdinalIgnoreCase))
                            {
                                AddMatch(def.Id, def.Semantics, "outward", explicitDir, outwardIds, inwardIds, anyIds);
                            }
                            else if (string.Equals(def.InwardLabel.Trim(), rawType, StringComparison.OrdinalIgnoreCase))
                            {
                                AddMatch(def.Id, def.Semantics, "inward", explicitDir, outwardIds, inwardIds, anyIds);
                            }
                            else if (string.Equals(def.Name.Trim(), rawType, StringComparison.OrdinalIgnoreCase))
                            {
                                AddMatch(def.Id, def.Semantics, "any", explicitDir, outwardIds, inwardIds, anyIds);
                            }
                        }
                    }

                    if (outwardIds.Count == 0 && inwardIds.Count == 0 && anyIds.Count == 0)
                    {
                        return Expression.Constant(false);
                    }

                    if (outwardIds.Count > 0)
                    {
                        var ids = await db.TaskLinks.AsNoTracking()
                            .Where(l => l.SourceTaskId == seedId.Value && outwardIds.Contains(l.LinkTypeDefinitionId))
                            .Select(l => l.TargetTaskId)
                            .Distinct()
                            .ToListAsync(ct);
                        relatedIds.UnionWith(ids);
                    }

                    if (inwardIds.Count > 0)
                    {
                        var ids = await db.TaskLinks.AsNoTracking()
                            .Where(l => l.TargetTaskId == seedId.Value && inwardIds.Contains(l.LinkTypeDefinitionId))
                            .Select(l => l.SourceTaskId)
                            .Distinct()
                            .ToListAsync(ct);
                        relatedIds.UnionWith(ids);
                    }

                    if (anyIds.Count > 0)
                    {
                        var ids = await db.TaskLinks.AsNoTracking()
                            .Where(l => (l.SourceTaskId == seedId.Value || l.TargetTaskId == seedId.Value) &&
                                        anyIds.Contains(l.LinkTypeDefinitionId))
                            .Select(l => l.SourceTaskId == seedId.Value ? l.TargetTaskId : l.SourceTaskId)
                            .Distinct()
                            .ToListAsync(ct);
                        relatedIds.UnionWith(ids);
                    }
                }

                Expression<Func<TaskItem, bool>> pred = t => relatedIds.Contains(t.Id);
                return Rebind(pred, param);
            }

            default:
                throw new JqlParseException($"未知的谓词函数 '{fn.Name}()'", fn.Line, fn.Column);
        }
    }

    private static Expression CompileIsEmpty(JqlIsEmptyExpr expr, ParameterExpression param)
    {
        var field = expr.Field.ToLowerInvariant();
        Expression<Func<TaskItem, bool>> pred = field switch
        {
            "assignee" => t => t.AssigneePrincipalId == null,
            "parent" => t => t.ParentTaskId == null,
            "description" or "text" => t => t.DescriptionMd == null || t.DescriptionMd == "",
            "key" => t => t.ShortKey == null,
            "cycle" => t => !t.CycleLinks.Any(),
            "label" or "labels" => t => !t.LabelLinks.Any(),
            "closed" => t => t.ClosedAt == null,
            _ => throw new JqlParseException(
                $"字段 '{expr.Field}' 不支持 IS EMPTY；可用字段：{string.Join(", ", SupportedFields)}",
                expr.Line, expr.Column)
        };

        var bound = Rebind(pred, param);
        return expr.Negated ? Expression.Not(bound) : bound;
    }

    private async Task<Expression> CompileInAsync(
        JqlInExpr expr,
        ParameterExpression param,
        Guid currentPrincipalId,
        Guid? workspaceId,
        CancellationToken ct)
    {
        if (expr.Values.Count == 0)
        {
            return Expression.Constant(expr.Negated);
        }

        Expression? combined = null;
        foreach (var val in expr.Values)
        {
            var eq = await CompileCompareAsync(
                new JqlCompareExpr(expr.Field, "=", val, expr.Line, expr.Column),
                param,
                currentPrincipalId,
                workspaceId,
                ct);
            combined = combined is null ? eq : Expression.OrElse(combined, eq);
        }

        return expr.Negated ? Expression.Not(combined!) : combined!;
    }

    private async Task<Expression> CompileCompareAsync(
        JqlCompareExpr expr,
        ParameterExpression param,
        Guid currentPrincipalId,
        Guid? workspaceId,
        CancellationToken ct)
    {
        var field = expr.Field.ToLowerInvariant();
        var op = expr.Operator;

        if (op == "!=")
        {
            var eq = await CompileCompareAsync(expr with { Operator = "=" }, param, currentPrincipalId, workspaceId, ct);
            return Expression.Not(eq);
        }

        switch (field)
        {
            case "project":
            {
                var raw = ExpectString(expr.Value, expr);
                Guid? projectId = Guid.TryParse(raw, out var gid) ? gid : null;
                var upper = raw.ToUpperInvariant();
                if (!projectId.HasValue)
                {
                    var pQuery = db.Projects.AsNoTracking();
                    if (workspaceId.HasValue)
                    {
                        pQuery = pQuery.Where(p => p.WorkspaceId == workspaceId.Value);
                    }
                    projectId = await pQuery
                        .Where(p => p.KeyPrefix == upper || p.Name.ToUpper() == upper)
                        .Select(p => (Guid?)p.Id)
                        .FirstOrDefaultAsync(ct);
                }

                if (!projectId.HasValue)
                {
                    return Expression.Constant(false);
                }

                var pid = projectId.Value;
                Expression<Func<TaskItem, bool>> pred = t =>
                    t.ProjectId == pid || t.ProjectLinks.Any(pl => pl.ProjectId == pid);
                return Rebind(pred, param);
            }

            case "key":
            {
                var raw = ExpectString(expr.Value, expr).ToUpperInvariant();
                if (op == "~")
                {
                    Expression<Func<TaskItem, bool>> pred = t => t.ShortKey != null && t.ShortKey.Contains(raw);
                    return Rebind(pred, param);
                }
                Expression<Func<TaskItem, bool>> exact = t =>
                    t.ShortKey == raw || t.KeyAliases.Any(a => a.OldKey == raw);
                return Rebind(exact, param);
            }

            case "number":
            {
                var raw = ExpectString(expr.Value, expr).TrimStart('#');
                if (!long.TryParse(raw, out var num))
                {
                    throw new JqlParseException($"number 期望整数，实际为 '{raw}'", expr.Line, expr.Column);
                }
                return CompareNumeric(t => t.Number, num, op, param, expr);
            }

            case "title":
            {
                var raw = ExpectString(expr.Value, expr);
                Expression<Func<TaskItem, bool>> pred = op == "~"
                    ? t => EF.Functions.ILike(t.Title, $"%{raw}%")
                    : t => t.Title == raw;
                return Rebind(pred, param);
            }

            case "text":
            {
                var raw = ExpectString(expr.Value, expr);
                Expression<Func<TaskItem, bool>> pred = t =>
                    EF.Functions.ILike(t.Title, $"%{raw}%") ||
                    (t.DescriptionMd != null && EF.Functions.ILike(t.DescriptionMd, $"%{raw}%")) ||
                    (t.ShortKey != null && EF.Functions.ILike(t.ShortKey, $"%{raw}%"));
                return Rebind(pred, param);
            }

            case "status":
            {
                var raw = ExpectString(expr.Value, expr).ToLowerInvariant();
                Expression<Func<TaskItem, bool>> pred = t => t.State!.Name.ToLower() == raw;
                return Rebind(pred, param);
            }

            case "category":
            {
                var cat = ParseEnum<StateCategory>(ExpectString(expr.Value, expr), expr);
                Expression<Func<TaskItem, bool>> pred = t => t.State!.Category == cat;
                return Rebind(pred, param);
            }

            case "resolution":
            {
                var res = ParseEnum<TaskResolution>(ExpectString(expr.Value, expr), expr);
                Expression<Func<TaskItem, bool>> pred = t => t.Resolution == res;
                return Rebind(pred, param);
            }

            case "priority":
            {
                var prio = ParseEnum<TaskPriority>(ExpectString(expr.Value, expr), expr);
                return op switch
                {
                    "=" => Rebind<TaskItem>(t => t.Priority == prio, param),
                    ">" => Rebind<TaskItem>(t => t.Priority > prio, param),
                    ">=" => Rebind<TaskItem>(t => t.Priority >= prio, param),
                    "<" => Rebind<TaskItem>(t => t.Priority < prio, param),
                    "<=" => Rebind<TaskItem>(t => t.Priority <= prio, param),
                    _ => throw new JqlParseException($"priority 不支持操作符 '{op}'", expr.Line, expr.Column)
                };
            }

            case "assignee":
            case "creator":
            {
                var ids = await ResolvePrincipalIdsAsync(expr.Value, currentPrincipalId, expr, ct);
                Expression<Func<TaskItem, bool>> pred = field == "assignee"
                    ? t => t.AssigneePrincipalId.HasValue && ids.Contains(t.AssigneePrincipalId.Value)
                    : t => ids.Contains(t.CreatorPrincipalId);
                return Rebind(pred, param);
            }

            case "cycle":
            {
                var cycleIds = await ResolveCycleIdsAsync(expr.Value, expr, workspaceId, ct);
                Expression<Func<TaskItem, bool>> pred = t => t.CycleLinks.Any(cl => cycleIds.Contains(cl.CycleId));
                return Rebind(pred, param);
            }

            case "label":
            case "labels":
            {
                var raw = ExpectString(expr.Value, expr).Trim().ToLowerInvariant();
                Expression<Func<TaskItem, bool>> pred = t => t.LabelLinks.Any(ll => ll.Label!.Name.ToLower() == raw);
                return Rebind(pred, param);
            }

            case "parent":
            {
                var raw = ExpectString(expr.Value, expr).TrimStart('#').ToUpperInvariant();
                if (Guid.TryParse(raw, out var pid))
                {
                    return Rebind<TaskItem>(t => t.ParentTaskId == pid, param);
                }
                if (long.TryParse(raw, out var pnum))
                {
                    return Rebind<TaskItem>(t => t.ParentTask != null && t.ParentTask.Number == pnum, param);
                }
                return Rebind<TaskItem>(t => t.ParentTask != null && t.ParentTask.ShortKey == raw, param);
            }

            case "isimplicit":
            {
                var raw = ExpectString(expr.Value, expr);
                if (!bool.TryParse(raw, out var flag))
                {
                    throw new JqlParseException("isImplicit 期望 true 或 false", expr.Line, expr.Column);
                }
                return Rebind<TaskItem>(t => t.Project!.IsImplicit == flag, param);
            }

            case "created":
            case "updated":
            case "closed":
            {
                var dt = ResolveDateTime(expr.Value, expr);
                Expression<Func<TaskItem, DateTimeOffset>> selector = field switch
                {
                    "created" => t => t.CreatedAt,
                    "updated" => t => t.UpdatedAt,
                    _ => t => t.ClosedAt ?? DateTimeOffset.MinValue
                };
                var prop = Rebind(selector, param);
                var constant = Expression.Constant(dt, typeof(DateTimeOffset));
                return op switch
                {
                    "=" => Expression.Equal(prop, constant),
                    ">" => Expression.GreaterThan(prop, constant),
                    ">=" => Expression.GreaterThanOrEqual(prop, constant),
                    "<" => Expression.LessThan(prop, constant),
                    "<=" => Expression.LessThanOrEqual(prop, constant),
                    _ => throw new JqlParseException($"日期字段不支持操作符 '{op}'", expr.Line, expr.Column)
                };
            }

            default:
                throw new JqlParseException(
                    $"未知字段 '{expr.Field}'；支持字段：{string.Join(", ", SupportedFields)}",
                    expr.Line, expr.Column);
        }
    }

    private async Task<HashSet<Guid>> ResolvePrincipalIdsAsync(
        JqlValue value,
        Guid currentPrincipalId,
        JqlCompareExpr expr,
        CancellationToken ct)
    {
        if (value is JqlFunctionValue fn)
        {
            switch (fn.Name.ToLowerInvariant())
            {
                case "currentuser":
                    return [currentPrincipalId];
                case "membersof":
                    if (fn.Args.Count != 1)
                    {
                        throw new JqlParseException("membersOf(groupName) 需要 1 个参数", fn.Line, fn.Column);
                    }
                    var groupName = fn.Args[0].ToLowerInvariant();
                    var memberIds = await db.GroupMembers
                        .AsNoTracking()
                        .Where(gm => gm.Group!.Name.ToLower() == groupName)
                        .Select(gm => gm.MemberId)
                        .ToListAsync(ct);
                    return memberIds.ToHashSet();
                default:
                    throw new JqlParseException($"人员字段不支持函数 '{fn.Name}()'", fn.Line, fn.Column);
            }
        }

        var raw = ((JqlLiteralValue)value).Raw;
        if (Guid.TryParse(raw, out var id))
        {
            return [id];
        }

        var lower = raw.ToLowerInvariant();
        var matched = await db.Principals
            .AsNoTracking()
            .Where(p => p.DisplayName.ToLower() == lower ||
                        (p.UserProfile != null && p.UserProfile.Username == lower))
            .Select(p => p.Id)
            .ToListAsync(ct);

        _ = expr;
        return matched.ToHashSet();
    }

    private async Task<HashSet<Guid>> ResolveCycleIdsAsync(
        JqlValue value,
        JqlCompareExpr expr,
        Guid? workspaceId,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var baseQuery = db.Cycles.AsNoTracking();
        if (workspaceId.HasValue)
        {
            baseQuery = baseQuery.Where(c => c.WorkspaceId == workspaceId.Value);
        }

        if (value is JqlFunctionValue fn)
        {
            return fn.Name.ToLowerInvariant() switch
            {
                "currentcycle" or "opensprints" => (await baseQuery
                    .Where(c => c.IsActive)
                    .Select(c => c.Id)
                    .ToListAsync(ct)).ToHashSet(),
                "futuresprints" => (await baseQuery
                    .Where(c => c.StartsAt.HasValue && c.StartsAt.Value > now)
                    .Select(c => c.Id)
                    .ToListAsync(ct)).ToHashSet(),
                "closedsprints" => (await baseQuery
                    .Where(c => !c.IsActive || (c.EndsAt.HasValue && c.EndsAt.Value < now))
                    .Select(c => c.Id)
                    .ToListAsync(ct)).ToHashSet(),
                _ => throw new JqlParseException($"cycle 字段不支持函数 '{fn.Name}()'", fn.Line, fn.Column)
            };
        }

        var raw = ((JqlLiteralValue)value).Raw;
        if (Guid.TryParse(raw, out var cid))
        {
            return [cid];
        }

        var lower = raw.ToLowerInvariant();
        var matched = await baseQuery
            .Where(c => c.Name.ToLower() == lower)
            .Select(c => c.Id)
            .ToListAsync(ct);

        _ = expr;
        return matched.ToHashSet();
    }

    private static DateTimeOffset ResolveDateTime(JqlValue value, JqlCompareExpr expr)
    {
        var now = DateTimeOffset.UtcNow;
        if (value is JqlFunctionValue fn)
        {
            var anchor = fn.Name.ToLowerInvariant() switch
            {
                "now" => now,
                "startofday" => new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero),
                "endofday" => new DateTimeOffset(now.Year, now.Month, now.Day, 23, 59, 59, TimeSpan.Zero),
                "startofweek" => StartOfWeek(now),
                "endofweek" => StartOfWeek(now).AddDays(7).AddSeconds(-1),
                "startofmonth" => new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero),
                _ => throw new JqlParseException($"不支持的时间函数 '{fn.Name}()'", fn.Line, fn.Column)
            };

            if (fn.Args.Count > 0)
            {
                anchor = ApplyOffset(anchor, fn.Args[0], fn.Line, fn.Column);
            }
            return anchor;
        }

        var raw = ((JqlLiteralValue)value).Raw;
        if (DateTimeOffset.TryParse(raw, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        if (OffsetRegex().IsMatch(raw))
        {
            return ApplyOffset(now, raw, expr.Line, expr.Column);
        }

        throw new JqlParseException($"无法解析时间值 '{raw}'", expr.Line, expr.Column);
    }

    private static DateTimeOffset StartOfWeek(DateTimeOffset dt)
    {
        var diff = (7 + (dt.DayOfWeek - DayOfWeek.Monday)) % 7;
        var monday = dt.AddDays(-diff);
        return new DateTimeOffset(monday.Year, monday.Month, monday.Day, 0, 0, 0, TimeSpan.Zero);
    }

    private static DateTimeOffset ApplyOffset(DateTimeOffset anchor, string offsetStr, int line, int col)
    {
        var m = OffsetRegex().Match(offsetStr.Trim());
        if (!m.Success)
        {
            throw new JqlParseException($"非法时间偏移 '{offsetStr}'，示例: -7d, +2w, -4h", line, col);
        }

        var amount = int.Parse(m.Groups[1].Value);
        var unit = m.Groups[2].Value.ToLowerInvariant();
        return unit switch
        {
            "m" => anchor.AddMinutes(amount),
            "h" => anchor.AddHours(amount),
            "d" => anchor.AddDays(amount),
            "w" => anchor.AddDays(amount * 7),
            _ => anchor
        };
    }

    private static string ExpectString(JqlValue value, JqlCompareExpr expr) => value switch
    {
        JqlLiteralValue lit => lit.Raw,
        _ => throw new JqlParseException($"字段 '{expr.Field}' 不支持函数值", expr.Line, expr.Column)
    };

    private static TEnum ParseEnum<TEnum>(string raw, JqlCompareExpr expr) where TEnum : struct, Enum
    {
        if (Enum.TryParse<TEnum>(raw, ignoreCase: true, out var val))
        {
            return val;
        }
        throw new JqlParseException(
            $"'{raw}' 不是合法的 {typeof(TEnum).Name} 值（可选：{string.Join(", ", Enum.GetNames<TEnum>())}）",
            expr.Line, expr.Column);
    }

    private static Expression CompareNumeric<TProp>(
        Expression<Func<TaskItem, TProp>> selector,
        TProp value,
        string op,
        ParameterExpression param,
        JqlCompareExpr expr)
    {
        var left = Rebind(selector, param);
        var right = Expression.Constant(value, typeof(TProp));
        return op switch
        {
            "=" => Expression.Equal(left, right),
            ">" => Expression.GreaterThan(left, right),
            ">=" => Expression.GreaterThanOrEqual(left, right),
            "<" => Expression.LessThan(left, right),
            "<=" => Expression.LessThanOrEqual(left, right),
            _ => throw new JqlParseException($"数值字段不支持操作符 '{op}'", expr.Line, expr.Column)
        };
    }

    private static Expression Rebind<T>(Expression<Func<T, bool>> expr, ParameterExpression target) =>
        new ParameterReplacer(expr.Parameters[0], target).Visit(expr.Body);

    private static Expression Rebind<T, TProp>(Expression<Func<T, TProp>> expr, ParameterExpression target) =>
        new ParameterReplacer(expr.Parameters[0], target).Visit(expr.Body);

    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == source ? target : base.VisitParameter(node);
    }

    [GeneratedRegex(@"^([+-]?\d+)([mhdw])$", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetRegex();
}
