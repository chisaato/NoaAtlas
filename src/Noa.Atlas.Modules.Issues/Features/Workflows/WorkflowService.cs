using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

public sealed record TransitionValidationResult(
    bool Allowed,
    string? ErrorMessage,
    IReadOnlyList<string> AllowedTargetNames);

public sealed class WorkflowService(IssuesDbContext db)
{
    public async Task<Workflow> ResolveProjectWorkflowAsync(Guid projectId, CancellationToken ct = default)
    {
        var workspaceId = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.WorkspaceId)
            .FirstOrDefaultAsync(ct);

        if (workspaceId.HasValue)
        {
            var batch = await ResolveProjectWorkflowsForWorkspaceAsync(workspaceId.Value, [projectId], ct);
            if (batch.TryGetValue(projectId, out var resolved))
            {
                return resolved;
            }
        }

        return await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .FirstAsync(w => w.WorkspaceId == null && w.Key == "simple", ct);
    }

    public async Task<Dictionary<Guid, Workflow>> ResolveProjectWorkflowsForWorkspaceAsync(
        Guid workspaceId,
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default)
    {
        if (projectIds.Count == 0)
        {
            return new Dictionary<Guid, Workflow>();
        }

        var projects = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId)
            .Select(p => new { p.Id, p.ParentId, p.WorkflowId, p.IsImplicit })
            .ToListAsync(ct);

        var wsDefaultWorkflowId = await db.Workspaces
            .AsNoTracking()
            .Where(w => w.Id == workspaceId)
            .Select(w => w.DefaultWorkflowId)
            .FirstOrDefaultAsync(ct);

        var workflows = await db.Workflows
            .AsNoTracking()
            .Where(w => w.WorkspaceId == null || w.WorkspaceId == workspaceId)
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .ToListAsync(ct);

        var wfById = workflows.ToDictionary(w => w.Id);
        var simpleWf = workflows.First(w => w.WorkspaceId == null && w.Key == "simple");
        var todoWf = workflows.First(w => w.WorkspaceId == null && w.Key == "todo");
        var wsDefaultWf = wsDefaultWorkflowId.HasValue && wfById.TryGetValue(wsDefaultWorkflowId.Value, out var d) ? d : null;

        var map = projects.ToDictionary(p => p.Id);
        var result = new Dictionary<Guid, Workflow>(projectIds.Count);

        foreach (var projectId in projectIds)
        {
            Workflow? resolved = null;
            Guid? cursor = projectId;
            var visited = new HashSet<Guid>();

            while (cursor.HasValue && map.TryGetValue(cursor.Value, out var node) && visited.Add(node.Id))
            {
                if (node.WorkflowId.HasValue && wfById.TryGetValue(node.WorkflowId.Value, out var explicitWf))
                {
                    resolved = explicitWf;
                    break;
                }

                cursor = node.ParentId;
            }

            if (resolved is null)
            {
                var isImplicit = map.TryGetValue(projectId, out var target) && target.IsImplicit;
                resolved = isImplicit ? todoWf : (wsDefaultWf ?? simpleWf);
            }

            result[projectId] = resolved;
        }

        return result;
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

    public static IReadOnlyList<WorkflowState> GetAllowedNextStates(Workflow workflow, Guid fromStateId)
    {
        var ordered = workflow.States.OrderBy(s => s.SortOrder).ToList();
        if (!workflow.StrictTransitions)
        {
            return ordered.Where(s => s.Id != fromStateId).ToList();
        }

        var allowedIds = workflow.Transitions
            .Where(t => t.FromStateId == fromStateId)
            .Select(t => t.ToStateId)
            .ToHashSet();

        return ordered.Where(s => allowedIds.Contains(s.Id)).ToList();
    }

    public static TransitionValidationResult ValidateTransition(Workflow workflow, Guid fromStateId, Guid toStateId)
    {
        if (fromStateId == toStateId || !workflow.StrictTransitions)
        {
            return new TransitionValidationResult(true, null, []);
        }

        var allowedNext = GetAllowedNextStates(workflow, fromStateId);
        if (allowedNext.Any(s => s.Id == toStateId))
        {
            return new TransitionValidationResult(true, null, allowedNext.Select(s => s.Name).ToList());
        }

        var fromName = workflow.States.FirstOrDefault(s => s.Id == fromStateId)?.Name ?? fromStateId.ToString();
        var toName = workflow.States.FirstOrDefault(s => s.Id == toStateId)?.Name ?? toStateId.ToString();
        var allowedNames = allowedNext.Select(s => s.Name).ToList();
        var allowedText = allowedNames.Count > 0 ? string.Join("、", allowedNames) : "无";

        return new TransitionValidationResult(
            false,
            $"工作流「{workflow.Name}」已启用严格流转，不能从「{fromName}」直接流转到「{toName}」。允许的目标状态：{allowedText}。",
            allowedNames);
    }

    public async Task<TransitionValidationResult> ValidateTransitionAsync(
        Guid projectId,
        Guid fromStateId,
        Guid toStateId,
        CancellationToken ct = default)
    {
        var wf = await ResolveProjectWorkflowAsync(projectId, ct);
        return ValidateTransition(wf, fromStateId, toStateId);
    }

    private Task<Workflow?> LoadWorkflowByIdAsync(Guid workflowId, CancellationToken ct) =>
        db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .Include(w => w.Transitions)
            .FirstOrDefaultAsync(w => w.Id == workflowId, ct);
}
