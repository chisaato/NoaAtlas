using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;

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

public sealed record StarMapConstellationResponse(
    IReadOnlyList<StarMapNodeResponse> Nodes,
    IReadOnlyList<StarMapEdgeResponse> Edges,
    int TotalNodeCount = 0,
    bool Truncated = false,
    int OmittedClosedCount = 0,
    int AppliedMaxNodes = StarMapConstellationService.DefaultMaxNodes);

public sealed class StarMapConstellationService(IssuesDbContext db)
{
    public const int DefaultMaxNodes = 150;
    public const int HardMaxNodes = 300;
    public const int DefaultMaxDepth = 3;
    public const int HardMaxDepth = 6;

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

                var nodeById = rawNodes.ToDictionary(n => n.Id);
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

                    // 向上扩展父任务（当父任务位于当前候选集内时）
                    if (nodeById.TryGetValue(cur, out var curNode) &&
                        curNode.ParentTaskId.HasValue &&
                        nodeById.ContainsKey(curNode.ParentTaskId.Value) &&
                        visited.Add(curNode.ParentTaskId.Value))
                    {
                        queue.Enqueue((curNode.ParentTaskId.Value, depth + 1));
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
