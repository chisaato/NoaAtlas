using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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
    int AppliedMaxNodes = StarMapConstellationService.DefaultMaxNodes,
    string Mode = StarMapConstellationService.ModeOverview,
    bool IsCached = false,
    DateTimeOffset? CachedAt = null,
    int? WindowDays = null,
    int? MaxFanoutPerNode = null,
    int OmittedFanoutCount = 0);

public sealed class StarMapConstellationService(
    IssuesDbContext db,
    IMemoryCache cache,
    TimeProvider timeProvider)
{
    public const string ModeFocus = "focus";
    public const string ModeOverview = "overview";

    public const int DefaultMaxNodes = 150;
    public const int HardMaxNodes = 300;
    public const int DefaultMaxDepth = 2;
    public const int HardMaxDepth = 4;
    public const int DefaultMaxFanoutPerNode = 12;
    public const int HardMaxFanoutPerNode = 30;
    public const int DefaultWindowDays = 30;
    public const int HardWindowDays = 365;

    public static readonly TimeSpan OverviewCacheTtl = TimeSpan.FromSeconds(120);
    public static readonly TimeSpan ForceRefreshCooldown = TimeSpan.FromSeconds(15);

    private sealed record RawStarMapNode(
        Guid Id,
        long Number,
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
        DateTimeOffset UpdatedAt,
        DateTimeOffset? ClosedAt);

    public async Task<StarMapConstellationResponse> BuildConstellationAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid? projectId = null,
        Guid? cycleId = null,
        Guid? rootTaskId = null,
        CancellationToken ct = default,
        bool includeClosed = false,
        int maxNodes = DefaultMaxNodes,
        int maxDepth = DefaultMaxDepth,
        string? mode = null,
        int maxFanoutPerNode = DefaultMaxFanoutPerNode,
        int windowDays = DefaultWindowDays,
        bool forceRefresh = false,
        Guid? workspaceId = null,
        Guid? principalId = null)
    {
        var effectiveMode = string.Equals(mode, ModeFocus, StringComparison.OrdinalIgnoreCase)
            ? ModeFocus
            : string.Equals(mode, ModeOverview, StringComparison.OrdinalIgnoreCase)
                ? ModeOverview
                : (rootTaskId.HasValue ? ModeFocus : ModeOverview);

        var appliedMaxNodes = Math.Clamp(maxNodes, 1, HardMaxNodes);
        var appliedMaxDepth = Math.Clamp(maxDepth, 1, HardMaxDepth);
        var appliedMaxFanout = Math.Clamp(maxFanoutPerNode, 1, HardMaxFanoutPerNode);
        var appliedWindowDays = Math.Clamp(windowDays, 0, HardWindowDays);

        if (effectiveMode == ModeOverview)
        {
            return await BuildOverviewWithCacheAsync(
                accessibleProjectIds,
                workspaceId,
                principalId,
                projectId,
                cycleId,
                includeClosed,
                appliedMaxNodes,
                appliedWindowDays,
                forceRefresh,
                ct);
        }

        return await ComputeConstellationAsync(
            effectiveMode,
            accessibleProjectIds,
            projectId,
            cycleId,
            rootTaskId,
            includeClosed,
            appliedMaxNodes,
            appliedMaxDepth,
            appliedMaxFanout,
            appliedWindowDays: null,
            ct);
    }

    private async Task<StarMapConstellationResponse> BuildOverviewWithCacheAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid? workspaceId,
        Guid? principalId,
        Guid? projectId,
        Guid? cycleId,
        bool includeClosed,
        int appliedMaxNodes,
        int appliedWindowDays,
        bool forceRefresh,
        CancellationToken ct)
    {
        var scopeHash = ComputeAccessScopeHash(accessibleProjectIds);
        var cacheKey = $"starmap:overview:{workspaceId}:{principalId}:{scopeHash}:{projectId}:{cycleId}:{appliedWindowDays}:{includeClosed}:{appliedMaxNodes}";
        var cooldownKey = $"starmap:refresh-cd:{workspaceId}:{principalId}";

        var bypassCache = false;
        if (forceRefresh && !cache.TryGetValue(cooldownKey, out _))
        {
            bypassCache = true;
        }

        if (!bypassCache && cache.TryGetValue(cacheKey, out StarMapConstellationResponse? cached) && cached is not null)
        {
            return cached with { IsCached = true };
        }

        var fresh = await ComputeConstellationAsync(
            ModeOverview,
            accessibleProjectIds,
            projectId,
            cycleId,
            rootTaskId: null,
            includeClosed,
            appliedMaxNodes,
            DefaultMaxDepth,
            DefaultMaxFanoutPerNode,
            appliedWindowDays,
            ct);

        cache.Set(cacheKey, fresh, OverviewCacheTtl);
        if (bypassCache)
        {
            cache.Set(cooldownKey, true, ForceRefreshCooldown);
        }

        return fresh;
    }

    private async Task<StarMapConstellationResponse> ComputeConstellationAsync(
        string effectiveMode,
        HashSet<Guid> accessibleProjectIds,
        Guid? projectId,
        Guid? cycleId,
        Guid? rootTaskId,
        bool includeClosed,
        int appliedMaxNodes,
        int appliedMaxDepth,
        int appliedMaxFanout,
        int? appliedWindowDays,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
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

        // Overview 模式受时间窗口保护，Focus 模式实时全量溯源不受 windowDays 限制
        if (effectiveMode == ModeOverview && appliedWindowDays.HasValue)
        {
            if (appliedWindowDays.Value == 0)
            {
                baseQuery = baseQuery.Where(t => t.State!.Category != StateCategory.Closed);
            }
            else
            {
                var cutoff = now.AddDays(-appliedWindowDays.Value);
                baseQuery = baseQuery.Where(t =>
                    t.State!.Category != StateCategory.Closed ||
                    t.UpdatedAt >= cutoff ||
                    (t.ClosedAt != null && t.ClosedAt >= cutoff));
            }
        }

        var rawNodes = await baseQuery
            .Select(t => new RawStarMapNode(
                t.Id,
                t.Number,
                t.ShortKey,
                t.Title,
                t.Emoji,
                t.ProjectId,
                t.Project!.Name,
                t.Project.KeyPrefix,
                t.Project.IsImplicit,
                t.ParentTaskId,
                t.State!.Name,
                t.State.Category,
                t.State.Color,
                t.Priority,
                t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null,
                t.AssigneePrincipal != null && t.AssigneePrincipal.UserProfile != null
                    ? t.AssigneePrincipal.UserProfile.Kind
                    : (PrincipalKind?)null,
                t.ChildTasks.Count,
                t.ChildTasks.Count(c => c.State!.Category == StateCategory.Closed),
                t.UpdatedAt,
                t.ClosedAt))
            .ToListAsync(ct);

        var omittedFanoutCount = 0;
        if (effectiveMode == ModeFocus && rootTaskId.HasValue)
        {
            (rawNodes, omittedFanoutCount) = await TraverseFocusSubgraphAsync(
                rawNodes,
                rootTaskId.Value,
                appliedMaxDepth,
                appliedMaxFanout,
                ct);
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

        var truncated = omittedFanoutCount > 0;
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
            appliedMaxNodes,
            effectiveMode,
            IsCached: false,
            CachedAt: now,
            WindowDays: effectiveMode == ModeOverview ? appliedWindowDays : null,
            MaxFanoutPerNode: effectiveMode == ModeFocus ? appliedMaxFanout : null,
            OmittedFanoutCount: omittedFanoutCount);
    }

    private async Task<(List<RawStarMapNode> Nodes, int OmittedFanoutCount)> TraverseFocusSubgraphAsync(
        List<RawStarMapNode> rawNodes,
        Guid rootTaskId,
        int appliedMaxDepth,
        int appliedMaxFanout,
        CancellationToken ct)
    {
        var nodeById = rawNodes.ToDictionary(n => n.Id);
        if (!nodeById.ContainsKey(rootTaskId))
        {
            return (rawNodes, 0);
        }

        var nodeSet = nodeById.Keys.ToHashSet();
        var scopeLinks = await db.TaskLinks
            .AsNoTracking()
            .Where(l => nodeSet.Contains(l.SourceTaskId) && nodeSet.Contains(l.TargetTaskId))
            .Select(l => new { l.SourceTaskId, l.TargetTaskId })
            .ToListAsync(ct);

        var childrenByParent = rawNodes
            .Where(n => n.ParentTaskId.HasValue && nodeById.ContainsKey(n.ParentTaskId.Value))
            .GroupBy(n => n.ParentTaskId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

        var outgoingBySource = scopeLinks
            .GroupBy(l => l.SourceTaskId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.TargetTaskId).Distinct().ToList());

        var incomingByTarget = scopeLinks
            .GroupBy(l => l.TargetTaskId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.SourceTaskId).Distinct().ToList());

        var visited = new HashSet<Guid> { rootTaskId };
        var omittedFanoutIds = new HashSet<Guid>();
        var queue = new Queue<(Guid Id, int Depth)>();
        queue.Enqueue((rootTaskId, 0));

        while (queue.Count > 0)
        {
            var (cur, depth) = queue.Dequeue();
            if (depth >= appliedMaxDepth)
            {
                continue;
            }

            // 1. 向上扩展父任务（单节点仅一个父任务，不受扇出截断）
            if (nodeById.TryGetValue(cur, out var curNode) &&
                curNode.ParentTaskId.HasValue &&
                nodeById.ContainsKey(curNode.ParentTaskId.Value) &&
                visited.Add(curNode.ParentTaskId.Value))
            {
                queue.Enqueue((curNode.ParentTaskId.Value, depth + 1));
            }

            // 2. 向下子任务、上游链接、下游链接分别受 maxFanoutPerNode 约束
            if (childrenByParent.TryGetValue(cur, out var childIds))
            {
                EnqueueTopFanout(childIds, depth + 1, appliedMaxFanout, nodeById, visited, omittedFanoutIds, queue);
            }

            if (incomingByTarget.TryGetValue(cur, out var upstreamIds))
            {
                EnqueueTopFanout(upstreamIds, depth + 1, appliedMaxFanout, nodeById, visited, omittedFanoutIds, queue);
            }

            if (outgoingBySource.TryGetValue(cur, out var downstreamIds))
            {
                EnqueueTopFanout(downstreamIds, depth + 1, appliedMaxFanout, nodeById, visited, omittedFanoutIds, queue);
            }
        }

        var filtered = rawNodes.Where(n => visited.Contains(n.Id)).ToList();
        var omittedCount = omittedFanoutIds.Count(id => !visited.Contains(id));
        return (filtered, omittedCount);
    }

    private static void EnqueueTopFanout(
        List<Guid> candidateIds,
        int nextDepth,
        int maxFanout,
        Dictionary<Guid, RawStarMapNode> nodeById,
        HashSet<Guid> visited,
        HashSet<Guid> omittedFanoutIds,
        Queue<(Guid Id, int Depth)> queue)
    {
        var unvisited = candidateIds
            .Where(id => !visited.Contains(id) && nodeById.ContainsKey(id))
            .OrderByDescending(id => nodeById[id].StateCategory != StateCategory.Closed ? 1 : 0)
            .ThenByDescending(id => nodeById[id].Priority)
            .ThenByDescending(id => nodeById[id].UpdatedAt)
            .ToList();

        for (var i = 0; i < unvisited.Count; i++)
        {
            var id = unvisited[i];
            if (i < maxFanout)
            {
                if (visited.Add(id))
                {
                    queue.Enqueue((id, nextDepth));
                }
            }
            else
            {
                omittedFanoutIds.Add(id);
            }
        }
    }

    private static string ComputeAccessScopeHash(HashSet<Guid> accessibleProjectIds)
    {
        if (accessibleProjectIds.Count == 0)
        {
            return "empty";
        }

        var sorted = accessibleProjectIds.OrderBy(id => id).Select(id => id.ToString("N"));
        var raw = string.Join(',', sorted);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16];
    }
}
