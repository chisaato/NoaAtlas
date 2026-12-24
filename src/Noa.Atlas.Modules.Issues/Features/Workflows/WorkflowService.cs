using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

public sealed class WorkflowService(IssuesDbContext db)
{
    public async Task<Workflow> ResolveProjectWorkflowAsync(Guid projectId, CancellationToken ct = default)
    {
        var projects = await db.Projects
            .AsNoTracking()
            .Select(p => new { p.Id, p.ParentId, p.WorkflowId, p.IsImplicit })
            .ToListAsync(ct);

        var map = projects.ToDictionary(p => p.Id);
        Guid? cursor = projectId;
        var visited = new HashSet<Guid>();

        while (cursor.HasValue && map.TryGetValue(cursor.Value, out var node) && visited.Add(node.Id))
        {
            if (node.WorkflowId.HasValue)
            {
                var wf = await db.Workflows
                    .AsNoTracking()
                    .Include(w => w.States.OrderBy(s => s.SortOrder))
                    .FirstOrDefaultAsync(w => w.Id == node.WorkflowId.Value, ct);
                if (wf is not null)
                {
                    return wf;
                }
            }

            cursor = node.ParentId;
        }

        var fallbackKey = map.TryGetValue(projectId, out var target) && target.IsImplicit ? "todo" : "simple";
        return await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .FirstAsync(w => w.WorkspaceId == null && w.Key == fallbackKey, ct);
    }

    public async Task<WorkflowState> GetDefaultStateForCategoryAsync(
        Guid workflowId,
        StateCategory category,
        CancellationToken ct = default)
    {
        var states = await db.WorkflowStates
            .AsNoTracking()
            .Where(s => s.WorkflowId == workflowId)
            .OrderBy(s => s.SortOrder)
            .ToListAsync(ct);

        return states.FirstOrDefault(s => s.Category == category && s.IsDefault)
            ?? states.FirstOrDefault(s => s.Category == category)
            ?? states.FirstOrDefault(s => s.IsDefault)
            ?? states.First();
    }
}
