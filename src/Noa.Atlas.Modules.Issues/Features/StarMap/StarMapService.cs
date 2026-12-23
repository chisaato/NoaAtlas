using Microsoft.EntityFrameworkCore;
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
    string Kind);

public sealed record StarMapConstellationResponse(
    IReadOnlyList<StarMapNodeResponse> Nodes,
    IReadOnlyList<StarMapEdgeResponse> Edges);

public sealed class StarMapService(IssuesDbContext db)
{
    public async Task<(bool Ok, string? Error)> AddLinkAsync(
        Guid sourceTaskId,
        Guid targetTaskId,
        TaskLinkType linkType,
        Guid actorPrincipalId,
        CancellationToken ct = default)
    {
        if (sourceTaskId == targetTaskId)
        {
            return (false, "任务不能与自身建立依赖关系。");
        }

        var exists = await db.TaskLinks.AnyAsync(
            l => l.SourceTaskId == sourceTaskId && l.TargetTaskId == targetTaskId && l.LinkType == linkType,
            ct);

        if (exists)
        {
            return (true, null);
        }

        if (linkType == TaskLinkType.Blocks)
        {
            // 递归 CTE 防成环检查：判断 target 是否已沿着 BLOCKS 边可达 source
            var wouldCycle = await db.Database
                .SqlQueryRaw<int>(
                    """
                    WITH RECURSIVE reach(node_id) AS (
                        SELECT target_task_id
                        FROM issues.task_links
                        WHERE source_task_id = {0} AND link_type = 'Blocks'
                        UNION
                        SELECT l.target_task_id
                        FROM issues.task_links l
                        INNER JOIN reach r ON l.source_task_id = r.node_id
                        WHERE l.link_type = 'Blocks'
                    )
                    SELECT COUNT(*)::int AS "Value" FROM reach WHERE node_id = {1}
                    """,
                    targetTaskId,
                    sourceTaskId)
                .FirstAsync(ct);

            if (wouldCycle > 0)
            {
                return (false, "检测到 DAG 阻塞闭环（Cycles are not allowed in BLOCKS links），已拒绝写入。");
            }
        }

        db.TaskLinks.Add(new TaskLink
        {
            SourceTaskId = sourceTaskId,
            TargetTaskId = targetTaskId,
            LinkType = linkType
        });

        db.TaskActivities.Add(new TaskActivity
        {
            TaskId = sourceTaskId,
            ActorPrincipalId = actorPrincipalId,
            Action = "LINKED",
            Field = linkType.ToString(),
            NewValue = targetTaskId.ToString()
        });

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<bool> RemoveLinkAsync(
        Guid sourceTaskId,
        Guid targetTaskId,
        TaskLinkType linkType,
        CancellationToken ct = default)
    {
        var link = await db.TaskLinks.FirstOrDefaultAsync(
            l => l.SourceTaskId == sourceTaskId && l.TargetTaskId == targetTaskId && l.LinkType == linkType,
            ct);

        if (link is null)
        {
            return false;
        }

        db.TaskLinks.Remove(link);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<StarMapConstellationResponse> BuildConstellationAsync(
        HashSet<Guid> accessibleProjectIds,
        Guid? projectId = null,
        Guid? cycleId = null,
        Guid? rootTaskId = null,
        CancellationToken ct = default)
    {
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
                ChildDone = t.ChildTasks.Count(c => c.State!.Category == StateCategory.Closed)
            })
            .ToListAsync(ct);

        if (rootTaskId.HasValue)
        {
            var allLinksForScope = await db.TaskLinks.AsNoTracking().ToListAsync(ct);
            var nodeSet = rawNodes.Select(n => n.Id).ToHashSet();
            if (nodeSet.Contains(rootTaskId.Value))
            {
                var visited = new HashSet<Guid> { rootTaskId.Value };
                var queue = new Queue<Guid>();
                queue.Enqueue(rootTaskId.Value);

                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    foreach (var n in rawNodes)
                    {
                        if ((n.ParentTaskId == cur || n.Id == cur) && visited.Add(n.Id))
                        {
                            queue.Enqueue(n.Id);
                        }
                    }
                    foreach (var l in allLinksForScope)
                    {
                        if (l.SourceTaskId == cur && nodeSet.Contains(l.TargetTaskId) && visited.Add(l.TargetTaskId))
                        {
                            queue.Enqueue(l.TargetTaskId);
                        }
                        if (l.TargetTaskId == cur && nodeSet.Contains(l.SourceTaskId) && visited.Add(l.SourceTaskId))
                        {
                            queue.Enqueue(l.SourceTaskId);
                        }
                    }
                }

                rawNodes = rawNodes.Where(n => visited.Contains(n.Id)).ToList();
            }
        }

        var visibleIds = rawNodes.Select(n => n.Id).ToHashSet();
        var links = await db.TaskLinks
            .AsNoTracking()
            .Where(l => visibleIds.Contains(l.SourceTaskId) && visibleIds.Contains(l.TargetTaskId))
            .Select(l => new
            {
                l.SourceTaskId,
                l.TargetTaskId,
                l.LinkType
            })
            .ToListAsync(ct);

        var openSet = rawNodes.Where(n => n.StateCategory != StateCategory.Closed).Select(n => n.Id).ToHashSet();
        var unresolvedByTarget = links
            .Where(l => l.LinkType == TaskLinkType.Blocks && openSet.Contains(l.SourceTaskId))
            .GroupBy(l => l.TargetTaskId)
            .ToDictionary(g => g.Key, g => g.Count());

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
            edges.Add(new StarMapEdgeResponse(
                l.SourceTaskId,
                l.TargetTaskId,
                l.LinkType.ToString()));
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

        return new StarMapConstellationResponse(nodes, edges);
    }
}
