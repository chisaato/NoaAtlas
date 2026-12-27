using Microsoft.EntityFrameworkCore;
using Npgsql;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

public sealed record StarMapNodeResponse(
    Guid Id,
    long Number,
    string DisplayKey,
    string? ShortKey,
    string Title,
    string? Emoji,
    Guid ProjectId,
    string ProjectName,
    string? ProjectPrefix,
    bool IsImplicit,
    Guid? ParentTaskId,
    string StateName,
    StateCategory StateCategory,
    string StateColor,
    TaskPriority Priority,
    string? AssigneeName,
    PrincipalKind? AssigneeKind,
    int ChildTotal,
    int ChildDone,
    int UnresolvedBlockerCount,
    bool IsReady);

public sealed record StarMapEdgeResponse(
    Guid Source,
    Guid Target,
    string Kind,
    string? LinkTypeKey = null,
    TaskLinkSemantics? Semantics = null,
    string? OutwardLabel = null,
    string? InwardLabel = null,
    string? Color = null);

public sealed record TaskLinkResult(
    Guid SourceTaskId,
    Guid TargetTaskId,
    TaskLinkType LinkType,
    Guid LinkTypeDefinitionId,
    string LinkTypeKey,
    string OutwardLabel,
    string InwardLabel,
    TaskLinkSemantics Semantics);

public sealed record StarMapConstellationResponse(
    IReadOnlyList<StarMapNodeResponse> Nodes,
    IReadOnlyList<StarMapEdgeResponse> Edges,
    int TotalNodeCount = 0,
    bool Truncated = false,
    int OmittedClosedCount = 0,
    int AppliedMaxNodes = StarMapService.DefaultMaxNodes);

public sealed class StarMapService(IssuesDbContext db)
{
    public const int DefaultMaxNodes = 150;
    public const int HardMaxNodes = 300;
    public const int DefaultMaxDepth = 3;
    public const int HardMaxDepth = 6;
    public async Task<(bool Ok, string? Error)> AddLinkAsync(
        Guid sourceTaskId,
        Guid targetTaskId,
        TaskLinkType linkType,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        var (ok, error, _) = await AddLinkAsync(
            sourceTaskId,
            targetTaskId,
            linkTypeKey: null,
            legacyLinkType: linkType,
            direction: TaskLinkDirection.Outward,
            actorPrincipalId,
            ct);
        return (ok, error);
    }

    public async Task<(bool Ok, string? Error, TaskLinkResult? Link)> AddLinkAsync(
        Guid currentTaskId,
        Guid targetTaskId,
        string? linkTypeKey,
        TaskLinkType? legacyLinkType,
        TaskLinkDirection direction,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        if (currentTaskId == targetTaskId)
        {
            return (false, "任务不能与自身建立依赖关系。", null);
        }

        var endpoints = await db.Tasks
            .AsNoTracking()
            .Where(t => t.Id == currentTaskId || t.Id == targetTaskId)
            .Select(t => new { t.Id, WorkspaceId = t.Project!.WorkspaceId })
            .ToListAsync(ct);
        if (endpoints.Count < 2)
        {
            return (false, "未找到源任务或目标任务。", null);
        }
        if (endpoints[0].WorkspaceId != endpoints[1].WorkspaceId)
        {
            return (false, "不能跨工作空间建立任务关联。", null);
        }

        var (definition, effectiveDirection, _, resolveError) = await ResolveDefinitionForWriteAsync(
            linkTypeKey,
            legacyLinkType,
            direction,
            requireEnabled: true,
            ct);

        if (definition is null)
        {
            return (false, resolveError ?? "未找到指定的任务关联类型。", null);
        }

        var isSymmetric = definition.Semantics == TaskLinkSemantics.Symmetric;
        Guid canonicalSourceId;
        Guid canonicalTargetId;
        if (isSymmetric)
        {
            // 对称关联按 ID 规范排序，避免并发双向写入产生重复行
            if (currentTaskId.CompareTo(targetTaskId) <= 0)
            {
                canonicalSourceId = currentTaskId;
                canonicalTargetId = targetTaskId;
            }
            else
            {
                canonicalSourceId = targetTaskId;
                canonicalTargetId = currentTaskId;
            }
        }
        else if (effectiveDirection == TaskLinkDirection.Inward)
        {
            canonicalSourceId = targetTaskId;
            canonicalTargetId = currentTaskId;
        }
        else
        {
            canonicalSourceId = currentTaskId;
            canonicalTargetId = targetTaskId;
        }
        var legacyType = TaskLinkTypesService.MapLegacyLinkType(definition.Semantics);

        var exists = isSymmetric
            ? await db.TaskLinks.AnyAsync(
                l => l.LinkTypeDefinitionId == definition.Id &&
                     ((l.SourceTaskId == currentTaskId && l.TargetTaskId == targetTaskId) ||
                      (l.SourceTaskId == targetTaskId && l.TargetTaskId == currentTaskId)),
                ct)
            : await db.TaskLinks.AnyAsync(
                l => l.SourceTaskId == canonicalSourceId &&
                     l.TargetTaskId == canonicalTargetId &&
                     l.LinkTypeDefinitionId == definition.Id,
                ct);

        var result = new TaskLinkResult(
            canonicalSourceId,
            canonicalTargetId,
            legacyType,
            definition.Id,
            definition.Key,
            definition.OutwardLabel,
            definition.InwardLabel,
            definition.Semantics);

        if (exists)
        {
            return (true, null, result);
        }

        var cycleError = await WouldCreateCycleAsync(canonicalSourceId, canonicalTargetId, definition, ct);
        if (cycleError is not null)
        {
            return (false, cycleError, null);
        }

        db.TaskLinks.Add(new TaskLink
        {
            SourceTaskId = canonicalSourceId,
            TargetTaskId = canonicalTargetId,
            LinkTypeDefinitionId = definition.Id,
            LinkType = legacyType
        });

        db.TaskActivities.Add(new TaskActivity
        {
            TaskId = canonicalSourceId,
            ActorPrincipalId = actorPrincipalId,
            Action = "LINKED",
            Field = isSymmetric ? definition.Key : definition.OutwardLabel,
            NewValue = canonicalTargetId.ToString()
        });

        db.TaskActivities.Add(new TaskActivity
        {
            TaskId = canonicalTargetId,
            ActorPrincipalId = actorPrincipalId,
            Action = "LINKED",
            Field = isSymmetric ? definition.Key : definition.InwardLabel,
            NewValue = canonicalSourceId.ToString()
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return (true, null, result);
        }

        return (true, null, result);
    }

    public static async Task<bool> HasExistingCycleForLinkTypeAsync(
        IssuesDbContext db,
        Guid linkTypeDefinitionId,
        CancellationToken ct = default)
    {
        var cycleCount = await db.Database
            .SqlQueryRaw<int>(
                """
                WITH RECURSIVE reach(node_id, start_id) AS (
                    SELECT l.target_task_id, l.source_task_id
                    FROM issues.task_links l
                    INNER JOIN issues.task_link_types t ON t.id = l.link_type_definition_id
                    WHERE t.semantics = 'Blocking' OR t.enforce_acyclic = TRUE OR l.link_type_definition_id = {0}
                    UNION
                    SELECT l.target_task_id, r.start_id
                    FROM issues.task_links l
                    INNER JOIN issues.task_link_types t ON t.id = l.link_type_definition_id
                    INNER JOIN reach r ON l.source_task_id = r.node_id
                    WHERE t.semantics = 'Blocking' OR t.enforce_acyclic = TRUE OR l.link_type_definition_id = {0}
                )
                SELECT COUNT(*)::int AS "Value" FROM reach WHERE node_id = start_id
                """,
                linkTypeDefinitionId)
            .FirstAsync(ct);

        return cycleCount > 0;
    }

    private async Task<string?> WouldCreateCycleAsync(
        Guid canonicalSourceId,
        Guid canonicalTargetId,
        TaskLinkTypeDefinition definition,
        CancellationToken ct)
    {
        if (definition.Semantics == TaskLinkSemantics.Blocking || definition.EnforceAcyclic)
        {
            var wouldCycle = await db.Database
                .SqlQueryRaw<int>(
                    """
                    WITH RECURSIVE reach(node_id) AS (
                        SELECT l.target_task_id
                        FROM issues.task_links l
                        INNER JOIN issues.task_link_types t ON t.id = l.link_type_definition_id
                        WHERE l.source_task_id = {0} AND (t.semantics = 'Blocking' OR t.enforce_acyclic = TRUE)
                        UNION
                        SELECT l.target_task_id
                        FROM issues.task_links l
                        INNER JOIN issues.task_link_types t ON t.id = l.link_type_definition_id
                        INNER JOIN reach r ON l.source_task_id = r.node_id
                        WHERE t.semantics = 'Blocking' OR t.enforce_acyclic = TRUE
                    )
                    SELECT COUNT(*)::int AS "Value" FROM reach WHERE node_id = {1}
                    """,
                    canonicalTargetId,
                    canonicalSourceId)
                .FirstAsync(ct);

            if (wouldCycle > 0)
            {
                return definition.Semantics == TaskLinkSemantics.Blocking
                    ? "检测到 DAG 阻塞闭环（Cycles are not allowed in BLOCKS links），已拒绝写入。"
                    : $"检测到 DAG 有向依赖闭环（「{definition.Name}」与现有防成环依赖构成环路），已拒绝写入。";
            }
        }

        return null;
    }

    public Task<bool> RemoveLinkAsync(
        Guid sourceTaskId,
        Guid targetTaskId,
        TaskLinkType linkType,
        CancellationToken ct = default) =>
        RemoveLinkAsync(sourceTaskId, targetTaskId, null, linkType, null, null, ct);

    public async Task<bool> RemoveLinkAsync(
        Guid currentTaskId,
        Guid targetTaskId,
        string? linkTypeKey,
        TaskLinkType? legacyLinkType,
        TaskLinkDirection? direction,
        Guid? actorPrincipalId = null,
        CancellationToken ct = default)
    {
        var (definition, effectiveDirection, resolvedByAlias, _) = await ResolveDefinitionForWriteAsync(
            linkTypeKey,
            legacyLinkType,
            direction ?? TaskLinkDirection.Outward,
            requireEnabled: false,
            ct);

        if (definition is null)
        {
            return false;
        }

        var directionSpecified = direction.HasValue || resolvedByAlias;
        TaskLink? link;
        if (definition.Semantics == TaskLinkSemantics.Symmetric || !directionSpecified)
        {
            link = await db.TaskLinks.FirstOrDefaultAsync(
                l => l.LinkTypeDefinitionId == definition.Id &&
                     ((l.SourceTaskId == currentTaskId && l.TargetTaskId == targetTaskId) ||
                      (l.SourceTaskId == targetTaskId && l.TargetTaskId == currentTaskId)),
                ct);
        }
        else if (effectiveDirection == TaskLinkDirection.Inward)
        {
            link = await db.TaskLinks.FirstOrDefaultAsync(
                l => l.SourceTaskId == targetTaskId &&
                     l.TargetTaskId == currentTaskId &&
                     l.LinkTypeDefinitionId == definition.Id,
                ct);
        }
        else
        {
            link = await db.TaskLinks.FirstOrDefaultAsync(
                l => l.SourceTaskId == currentTaskId &&
                     l.TargetTaskId == targetTaskId &&
                     l.LinkTypeDefinitionId == definition.Id,
                ct);
        }

        if (link is null)
        {
            return false;
        }

        var isSymmetric = definition.Semantics == TaskLinkSemantics.Symmetric;
        db.TaskLinks.Remove(link);

        if (actorPrincipalId.HasValue)
        {
            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = link.SourceTaskId,
                ActorPrincipalId = actorPrincipalId.Value,
                Action = "UNLINKED",
                Field = isSymmetric ? definition.Key : definition.OutwardLabel,
                OldValue = link.TargetTaskId.ToString()
            });

            db.TaskActivities.Add(new TaskActivity
            {
                TaskId = link.TargetTaskId,
                ActorPrincipalId = actorPrincipalId.Value,
                Action = "UNLINKED",
                Field = isSymmetric ? definition.Key : definition.InwardLabel,
                OldValue = link.SourceTaskId.ToString()
            });
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<(TaskLinkTypeDefinition? Definition, TaskLinkDirection Direction, bool DirectionResolvedByAlias, string? Error)> ResolveDefinitionForWriteAsync(
        string? linkTypeKey,
        TaskLinkType? legacyLinkType,
        TaskLinkDirection requestedDirection,
        bool requireEnabled,
        CancellationToken ct)
    {
        var effectiveDirection = requestedDirection;
        var resolvedByAlias = false;
        string targetKey;

        if (!string.IsNullOrWhiteSpace(linkTypeKey))
        {
            var raw = TaskLinkTypesService.NormalizeKey(linkTypeKey);
            switch (raw)
            {
                case "blocked_by":
                case "blockedby":
                case "depends_on":
                case "dependson":
                    targetKey = "blocks";
                    effectiveDirection = TaskLinkDirection.Inward;
                    resolvedByAlias = true;
                    break;
                case "duplicated_by":
                case "duplicatedby":
                    targetKey = "duplicates";
                    effectiveDirection = TaskLinkDirection.Inward;
                    resolvedByAlias = true;
                    break;
                case "follows":
                case "followed_by":
                case "followedby":
                    targetKey = "precedes";
                    effectiveDirection = TaskLinkDirection.Inward;
                    resolvedByAlias = true;
                    break;
                default:
                    targetKey = raw;
                    break;
            }
        }
        else
        {
            targetKey = TaskLinkTypesService.MapLegacyLinkTypeKey(legacyLinkType ?? TaskLinkType.Blocks);
        }

        var definition = await db.TaskLinkTypes
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == targetKey, ct);

        if (definition is null)
        {
            return (null, effectiveDirection, resolvedByAlias, $"未找到关联类型 '{targetKey}'。");
        }

        if (requireEnabled && !definition.IsEnabled)
        {
            return (null, effectiveDirection, resolvedByAlias, $"关联类型 '{definition.Name}' 已停用，无法新建连线。");
        }

        if (definition.Semantics == TaskLinkSemantics.Symmetric)
        {
            effectiveDirection = TaskLinkDirection.Symmetric;
        }

        return (definition, effectiveDirection, resolvedByAlias, null);
    }

    public async Task<StarMapConstellationResponse> BuildConstellationAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid? projectId = null,
        Guid? cycleId = null,
        Guid? rootTaskId = null,
        CancellationToken ct = default,
        bool includeClosed = false,
        int maxNodes = DefaultMaxNodes,
        int maxDepth = DefaultMaxDepth)
    {
        var appliedMaxNodes = Math.Clamp(maxNodes, 1, HardMaxNodes);
        var appliedMaxDepth = Math.Clamp(maxDepth, 1, HardMaxDepth);

        var baseQuery = db.Tasks
            .AsNoTracking()
            .Where(t => accessibleProjectIds.Contains(t.ProjectId) ||
                        t.ProjectLinks.Any(pl => accessibleProjectIds.Contains(pl.ProjectId)));

        if (projectId.HasValue)
        {
            baseQuery = baseQuery.Where(t => t.ProjectId == projectId.Value || t.ProjectLinks.Any(pl => pl.ProjectId == projectId.Value));
        }

        if (cycleId.HasValue)
        {
            baseQuery = baseQuery.Where(t => t.CycleLinks.Any(cl => cl.CycleId == cycleId.Value));
        }

        var rawNodes = await baseQuery
            .Select(t => new
            {
                t.Id,
                t.Number,
                t.ShortKey,
                t.Title,
                t.Emoji,
                t.ProjectId,
                ProjectName = t.Project!.Name,
                ProjectPrefix = t.Project.KeyPrefix,
                IsImplicit = t.Project.IsImplicit,
                t.ParentTaskId,
                StateName = t.State!.Name,
                StateCategory = t.State.Category,
                StateColor = t.State.Color,
                t.Priority,
                AssigneeName = t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null,
                AssigneeKind = t.AssigneePrincipal != null && t.AssigneePrincipal.UserProfile != null
                    ? t.AssigneePrincipal.UserProfile.Kind
                    : (PrincipalKind?)null,
                ChildTotal = t.ChildTasks.Count,
                ChildDone = t.ChildTasks.Count(c => c.State!.Category == StateCategory.Closed),
                t.UpdatedAt
            })
            .ToListAsync(ct);

        if (rootTaskId.HasValue)
        {
            var nodeSet = rawNodes.Select(n => n.Id).ToHashSet();
            if (nodeSet.Contains(rootTaskId.Value))
            {
                var scopeLinks = await db.TaskLinks
                    .AsNoTracking()
                    .Where(l => nodeSet.Contains(l.SourceTaskId) && nodeSet.Contains(l.TargetTaskId))
                    .Select(l => new { l.SourceTaskId, l.TargetTaskId })
                    .ToListAsync(ct);

                var visited = new HashSet<Guid> { rootTaskId.Value };
                var queue = new Queue<(Guid Id, int Depth)>();
                queue.Enqueue((rootTaskId.Value, 0));

                while (queue.Count > 0)
                {
                    var (cur, depth) = queue.Dequeue();
                    if (depth >= appliedMaxDepth)
                    {
                        continue;
                    }

                    foreach (var n in rawNodes)
                    {
                        if (n.ParentTaskId == cur && visited.Add(n.Id))
                        {
                            queue.Enqueue((n.Id, depth + 1));
                        }
                    }

                    foreach (var l in scopeLinks)
                    {
                        if (l.SourceTaskId == cur && visited.Add(l.TargetTaskId))
                        {
                            queue.Enqueue((l.TargetTaskId, depth + 1));
                        }
                        if (l.TargetTaskId == cur && visited.Add(l.SourceTaskId))
                        {
                            queue.Enqueue((l.SourceTaskId, depth + 1));
                        }
                    }
                }

                rawNodes = rawNodes.Where(n => visited.Contains(n.Id)).ToList();
            }
        }

        var totalNodeCount = rawNodes.Count;
        var omittedClosedCount = 0;
        if (!includeClosed)
        {
            var kept = new List<int>(rawNodes.Count);
            for (var i = 0; i < rawNodes.Count; i++)
            {
                var n = rawNodes[i];
                if (n.StateCategory == StateCategory.Closed && (!rootTaskId.HasValue || n.Id != rootTaskId.Value))
                {
                    omittedClosedCount++;
                }
                else
                {
                    kept.Add(i);
                }
            }

            if (omittedClosedCount > 0)
            {
                rawNodes = kept.Select(i => rawNodes[i]).ToList();
            }
        }

        var truncated = false;
        if (rawNodes.Count > appliedMaxNodes)
        {
            truncated = true;
            var candidateIds = rawNodes.Select(n => n.Id).ToHashSet();
            var candidateLinks = await db.TaskLinks
                .AsNoTracking()
                .Where(l => candidateIds.Contains(l.SourceTaskId) &&
                            candidateIds.Contains(l.TargetTaskId))
                .Select(l => new
                {
                    l.SourceTaskId,
                    l.TargetTaskId,
                    Semantics = l.LinkTypeDefinition!.Semantics
                })
                .ToListAsync(ct);

            var blockingNodeIds = candidateLinks
                .Where(l => l.Semantics == TaskLinkSemantics.Blocking)
                .SelectMany(l => new[] { l.SourceTaskId, l.TargetTaskId })
                .ToHashSet();

            var directRootNeighborIds = new HashSet<Guid>();
            if (rootTaskId.HasValue)
            {
                var rootParentId = rawNodes.FirstOrDefault(n => n.Id == rootTaskId.Value)?.ParentTaskId;
                foreach (var n in rawNodes)
                {
                    if (n.ParentTaskId == rootTaskId.Value || (rootParentId.HasValue && n.Id == rootParentId.Value))
                    {
                        directRootNeighborIds.Add(n.Id);
                    }
                }

                foreach (var l in candidateLinks)
                {
                    if (l.SourceTaskId == rootTaskId.Value)
                    {
                        directRootNeighborIds.Add(l.TargetTaskId);
                    }
                    else if (l.TargetTaskId == rootTaskId.Value)
                    {
                        directRootNeighborIds.Add(l.SourceTaskId);
                    }
                }
            }

            rawNodes = rawNodes
                .OrderByDescending(n => rootTaskId.HasValue && n.Id == rootTaskId.Value ? 1 : 0)
                .ThenByDescending(n => directRootNeighborIds.Contains(n.Id) ? 1 : 0)
                .ThenByDescending(n => n.StateCategory == StateCategory.Active ? 2 : n.StateCategory == StateCategory.Open ? 1 : 0)
                .ThenByDescending(n => blockingNodeIds.Contains(n.Id) ? 1 : 0)
                .ThenByDescending(n => n.UpdatedAt)
                .Take(appliedMaxNodes)
                .ToList();
        }

        var visibleIds = rawNodes.Select(n => n.Id).ToHashSet();
        var links = await db.TaskLinks
            .AsNoTracking()
            .Where(l => visibleIds.Contains(l.SourceTaskId) && visibleIds.Contains(l.TargetTaskId))
            .Select(l => new
            {
                l.SourceTaskId,
                l.TargetTaskId,
                l.LinkType,
                LinkTypeKey = l.LinkTypeDefinition!.Key,
                Semantics = l.LinkTypeDefinition.Semantics,
                OutwardLabel = l.LinkTypeDefinition.OutwardLabel,
                InwardLabel = l.LinkTypeDefinition.InwardLabel,
                Color = l.LinkTypeDefinition.Color
            })
            .ToListAsync(ct);

        var unresolvedByTarget = (await db.TaskLinks
            .AsNoTracking()
            .Where(l => visibleIds.Contains(l.TargetTaskId) &&
                        l.LinkTypeDefinition!.Semantics == TaskLinkSemantics.Blocking &&
                        l.SourceTask!.State!.Category != StateCategory.Closed)
            .GroupBy(l => l.TargetTaskId)
            .Select(g => new { TaskId = g.Key, Count = g.Count() })
            .ToListAsync(ct))
            .ToDictionary(x => x.TaskId, x => x.Count);

        var nodes = rawNodes
            .Select(n => new StarMapNodeResponse(
                n.Id,
                n.Number,
                n.ShortKey ?? $"#{n.Number}",
                n.ShortKey,
                n.Title,
                n.Emoji,
                n.ProjectId,
                n.ProjectName,
                n.ProjectPrefix,
                n.IsImplicit,
                n.ParentTaskId,
                n.StateName,
                n.StateCategory,
                n.StateColor,
                n.Priority,
                n.AssigneeName,
                n.AssigneeKind,
                n.ChildTotal,
                n.ChildDone,
                unresolvedByTarget.GetValueOrDefault(n.Id, 0),
                n.StateCategory != StateCategory.Closed && unresolvedByTarget.GetValueOrDefault(n.Id, 0) == 0))
            .ToArray();

        var edges = new List<StarMapEdgeResponse>();
        foreach (var l in links)
        {
            var kind = l.Semantics switch
            {
                TaskLinkSemantics.Blocking => "Blocks",
                TaskLinkSemantics.Directed => "Directed",
                TaskLinkSemantics.Duplicate => "Duplicates",
                _ => "RelatesTo"
            };
            edges.Add(new StarMapEdgeResponse(
                l.SourceTaskId,
                l.TargetTaskId,
                kind,
                l.LinkTypeKey,
                l.Semantics,
                l.OutwardLabel,
                l.InwardLabel,
                l.Color));
        }

        foreach (var n in rawNodes)
        {
            if (n.ParentTaskId.HasValue && visibleIds.Contains(n.ParentTaskId.Value))
            {
                edges.Add(new StarMapEdgeResponse(
                    n.ParentTaskId.Value,
                    n.Id,
                    "ParentChild"));
            }
        }

        return new StarMapConstellationResponse(
            nodes,
            edges,
            totalNodeCount,
            truncated,
            omittedClosedCount,
            appliedMaxNodes);
    }
}
