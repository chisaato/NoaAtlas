using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Jql;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

[ApiController]
[Route("api/tasks")]
public sealed class TasksController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    ProjectAccessService accessService,
    TaskIdentifierResolver resolver,
    TaskService taskService,
    JqlCompiler jqlCompiler) : ControllerBase
{
    public sealed record CreateTaskRequest(
        Guid? ProjectId,
        string? ProjectKey,
        string Title,
        string? DescriptionMd,
        string? Emoji,
        Guid? StateId,
        StateCategory? InitialCategory,
        TaskPriority Priority = TaskPriority.Medium,
        Guid? ParentTaskId = null,
        Guid? AssigneePrincipalId = null,
        Guid? CycleId = null);

    public sealed record UpdateTaskRequest(
        string? Title,
        string? DescriptionMd,
        string? Emoji,
        Guid? StateId,
        StateCategory? TargetCategory,
        TaskResolution? Resolution,
        TaskPriority? Priority,
        double? SortOrder,
        Guid? AssigneePrincipalId,
        bool ClearAssignee = false,
        Guid? ParentTaskId = null,
        bool ClearParent = false,
        Guid? MoveToProjectId = null,
        string? NewShortKey = null,
        string? SummaryComment = null,
        bool IsAgentSummary = false);

    public sealed record AddCommentRequest(string ContentMd, bool IsAgentSummary = false);

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? jql,
        [FromQuery] Guid? projectId,
        [FromQuery] string? projectKey,
        [FromQuery] bool includeSubtree = true,
        [FromQuery] Guid? cycleId = null,
        [FromQuery] StateCategory? category = null,
        [FromQuery] bool readyOnly = false,
        [FromQuery] bool includeImplicit = true,
        [FromQuery] string? q = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var accessibleIds = await accessService.GetAccessibleProjectIdsAsync(current.PrincipalId, AclRole.Viewer, ct);

        var query = db.Tasks
            .AsNoTracking()
            .Where(t => accessibleIds.Contains(t.ProjectId) ||
                        t.ProjectLinks.Any(pl => accessibleIds.Contains(pl.ProjectId)));

        if (!string.IsNullOrWhiteSpace(jql))
        {
            try
            {
                var expr = await jqlCompiler.CompileAsync(jql, current.PrincipalId, ct);
                query = query.Where(expr);
            }
            catch (JqlParseException ex)
            {
                return BadRequest(new
                {
                    error = ex.Message,
                    line = ex.Line,
                    column = ex.Column,
                    supportedFields = JqlCompiler.SupportedFields
                });
            }
        }

        if (!includeImplicit && !projectId.HasValue && string.IsNullOrWhiteSpace(projectKey))
        {
            query = query.Where(t => !t.Project!.IsImplicit);
        }

        if (projectId.HasValue || !string.IsNullOrWhiteSpace(projectKey))
        {
            Guid? rootProjectId = projectId;
            if (!rootProjectId.HasValue && !string.IsNullOrWhiteSpace(projectKey))
            {
                var norm = projectKey.Trim().ToUpperInvariant();
                rootProjectId = await db.Projects
                    .AsNoTracking()
                    .Where(p => accessibleIds.Contains(p.Id) && p.KeyPrefix == norm)
                    .Select(p => (Guid?)p.Id)
                    .FirstOrDefaultAsync(ct);

                if (!rootProjectId.HasValue)
                {
                    return Ok(Array.Empty<object>());
                }
            }

            if (rootProjectId.HasValue)
            {
                if (!accessibleIds.Contains(rootProjectId.Value))
                {
                    return Forbid();
                }

                HashSet<Guid> targetSet;
                if (includeSubtree)
                {
                    var all = await db.Projects
                        .AsNoTracking()
                        .Where(p => accessibleIds.Contains(p.Id))
                        .Select(p => new { p.Id, Path = p.Path.ToString() })
                        .ToListAsync(ct);

                    var rootPath = all.FirstOrDefault(p => p.Id == rootProjectId.Value)?.Path;
                    targetSet = rootPath is null
                        ? [rootProjectId.Value]
                        : all.Where(p => p.Path == rootPath || p.Path.StartsWith(rootPath + ".", StringComparison.Ordinal))
                             .Select(p => p.Id)
                             .ToHashSet();
                }
                else
                {
                    targetSet = [rootProjectId.Value];
                }

                query = query.Where(t => targetSet.Contains(t.ProjectId) || t.ProjectLinks.Any(pl => targetSet.Contains(pl.ProjectId)));
            }
        }

        if (cycleId.HasValue)
        {
            query = query.Where(t => t.CycleLinks.Any(cl => cl.CycleId == cycleId.Value));
        }

        if (category.HasValue)
        {
            query = query.Where(t => t.State!.Category == category.Value);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            var numCandidate = term.TrimStart('#');
            if (long.TryParse(numCandidate, out var num))
            {
                query = query.Where(t => t.Number == num || EF.Functions.ILike(t.Title, $"%{term}%"));
            }
            else
            {
                query = query.Where(t =>
                    EF.Functions.ILike(t.Title, $"%{term}%") ||
                    (t.ShortKey != null && EF.Functions.ILike(t.ShortKey, $"%{term}%")) ||
                    (t.DescriptionMd != null && EF.Functions.ILike(t.DescriptionMd, $"%{term}%")));
            }
        }

        var blockedTaskIds = (await db.TaskLinks
            .AsNoTracking()
            .Where(l => l.LinkType == TaskLinkType.Blocks && l.SourceTask!.State!.Category != StateCategory.Closed)
            .GroupBy(l => l.TargetTaskId)
            .Select(g => new { TaskId = g.Key, Count = g.Count() })
            .ToListAsync(ct))
            .ToDictionary(x => x.TaskId, x => x.Count);

        var items = await query
            .OrderBy(t => t.State!.Category)
            .ThenBy(t => t.SortOrder)
            .ThenBy(t => t.CreatedAt)
            .Select(t => new
            {
                t.Id,
                t.Number,
                t.ProjectId,
                ProjectName = t.Project!.Name,
                ProjectPrefix = t.Project.KeyPrefix,
                IsImplicitProject = t.Project.IsImplicit,
                t.NamespaceProjectId,
                t.SeqNum,
                t.ShortKey,
                t.ParentTaskId,
                t.StateId,
                StateName = t.State!.Name,
                StateCategory = t.State.Category,
                StateColor = t.State.Color,
                t.Resolution,
                t.Title,
                t.DescriptionMd,
                t.Emoji,
                t.Priority,
                t.SortOrder,
                t.AssigneePrincipalId,
                AssigneeName = t.AssigneePrincipal != null ? t.AssigneePrincipal.DisplayName : null,
                AssigneeKind = t.AssigneePrincipal != null && t.AssigneePrincipal.UserProfile != null
                    ? t.AssigneePrincipal.UserProfile.Kind
                    : (PrincipalKind?)null,
                t.CreatorPrincipalId,
                ChildTotal = t.ChildTasks.Count,
                ChildDone = t.ChildTasks.Count(c => c.State!.Category == StateCategory.Closed),
                CycleIds = t.CycleLinks.Select(cl => cl.CycleId).ToList(),
                MountedProjectIds = t.ProjectLinks.Select(pl => pl.ProjectId).ToList(),
                t.CreatedAt,
                t.UpdatedAt,
                t.ClosedAt
            })
            .ToListAsync(ct);

        var projected = items
            .Select(i =>
            {
                var blockers = blockedTaskIds.GetValueOrDefault(i.Id, 0);
                return new
                {
                    i.Id,
                    i.Number,
                    DisplayKey = i.ShortKey ?? $"#{i.Number}",
                    i.ProjectId,
                    i.ProjectName,
                    i.ProjectPrefix,
                    i.IsImplicitProject,
                    i.NamespaceProjectId,
                    i.SeqNum,
                    i.ShortKey,
                    i.ParentTaskId,
                    i.StateId,
                    i.StateName,
                    i.StateCategory,
                    i.StateColor,
                    i.Resolution,
                    i.Title,
                    i.DescriptionMd,
                    i.Emoji,
                    i.Priority,
                    i.SortOrder,
                    i.AssigneePrincipalId,
                    i.AssigneeName,
                    i.AssigneeKind,
                    i.CreatorPrincipalId,
                    i.ChildTotal,
                    i.ChildDone,
                    UnresolvedBlockerCount = blockers,
                    IsReady = i.StateCategory != StateCategory.Closed && blockers == 0,
                    i.CycleIds,
                    i.MountedProjectIds,
                    i.CreatedAt,
                    i.UpdatedAt,
                    i.ClosedAt
                };
            })
            .Where(i => !readyOnly || i.IsReady)
            .ToList();

        return Ok(projected);
    }

    [HttpGet("{idOrKey}")]
    public async Task<IActionResult> GetByIdOrKey(string idOrKey, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Viewer, ct))
        {
            return Forbid();
        }

        var aliases = await db.TaskKeyAliases
            .AsNoTracking()
            .Where(a => a.TaskId == task.Id)
            .Select(a => a.OldKey)
            .ToListAsync(ct);

        var children = await db.Tasks
            .AsNoTracking()
            .Where(c => c.ParentTaskId == task.Id)
            .OrderBy(c => c.SortOrder)
            .Select(c => new
            {
                c.Id,
                c.Number,
                c.ShortKey,
                DisplayKey = c.ShortKey ?? $"#{c.Number}",
                c.Title,
                StateName = c.State!.Name,
                StateCategory = c.State.Category,
                StateColor = c.State.Color,
                c.Priority
            })
            .ToListAsync(ct);

        var links = await db.TaskLinks
            .AsNoTracking()
            .Where(l => l.SourceTaskId == task.Id || l.TargetTaskId == task.Id)
            .Select(l => new
            {
                l.SourceTaskId,
                SourceKey = l.SourceTask!.ShortKey ?? $"#{l.SourceTask.Number}",
                SourceTitle = l.SourceTask.Title,
                SourceCategory = l.SourceTask.State!.Category,
                l.TargetTaskId,
                TargetKey = l.TargetTask!.ShortKey ?? $"#{l.TargetTask.Number}",
                TargetTitle = l.TargetTask.Title,
                TargetCategory = l.TargetTask.State!.Category,
                l.LinkType
            })
            .ToListAsync(ct);

        var activities = await db.TaskActivities
            .AsNoTracking()
            .Where(a => a.TaskId == task.Id)
            .OrderByDescending(a => a.CreatedAt)
            .Take(50)
            .Select(a => new
            {
                a.Id,
                a.ActorPrincipalId,
                ActorName = a.ActorPrincipal!.DisplayName,
                ActorKind = a.ActorPrincipal.UserProfile != null ? a.ActorPrincipal.UserProfile.Kind : (PrincipalKind?)null,
                a.Action,
                a.Field,
                a.OldValue,
                a.NewValue,
                a.DetailMd,
                a.IsAgentSummary,
                a.CreatedAt
            })
            .ToListAsync(ct);

        var cycleIds = await db.CycleTasks
            .AsNoTracking()
            .Where(ctItem => ctItem.TaskId == task.Id)
            .Select(ctItem => ctItem.CycleId)
            .ToListAsync(ct);

        var mountedProjectIds = await db.ProjectTasks
            .AsNoTracking()
            .Where(pt => pt.TaskId == task.Id)
            .Select(pt => pt.ProjectId)
            .ToListAsync(ct);

        // 与 List 投影保持一致：统计尚未关闭的源任务指向本任务的 Blocks 依赖
        var unresolvedBlockers = links.Count(l =>
            l.TargetTaskId == task.Id &&
            l.LinkType == TaskLinkType.Blocks &&
            l.SourceCategory != StateCategory.Closed);
        var stateCategory = task.State?.Category;

        return Ok(new
        {
            task.Id,
            task.Number,
            DisplayKey = task.ShortKey ?? $"#{task.Number}",
            task.ProjectId,
            ProjectName = task.Project?.Name,
            ProjectPrefix = task.Project?.KeyPrefix,
            IsImplicitProject = task.Project?.IsImplicit ?? false,
            task.NamespaceProjectId,
            task.SeqNum,
            task.ShortKey,
            Aliases = aliases,
            task.ParentTaskId,
            task.StateId,
            StateName = task.State?.Name,
            StateCategory = stateCategory,
            StateColor = task.State?.Color,
            task.Resolution,
            task.Title,
            task.DescriptionMd,
            task.Emoji,
            task.Priority,
            task.SortOrder,
            task.AssigneePrincipalId,
            AssigneeName = task.AssigneePrincipal?.DisplayName,
            AssigneeKind = task.AssigneePrincipal?.UserProfile?.Kind,
            task.CreatorPrincipalId,
            ChildTotal = children.Count,
            ChildDone = children.Count(c => c.StateCategory == StateCategory.Closed),
            UnresolvedBlockerCount = unresolvedBlockers,
            IsReady = stateCategory.HasValue && stateCategory.Value != StateCategory.Closed && unresolvedBlockers == 0,
            CycleIds = cycleIds,
            MountedProjectIds = mountedProjectIds,
            Children = children,
            Links = links,
            Activities = activities,
            task.CreatedAt,
            task.UpdatedAt,
            task.ClosedAt
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTaskRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Title))
        {
            return BadRequest(new { error = "任务标题不能为空。" });
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        if (req.ProjectId.HasValue &&
            !await accessService.HasProjectAccessAsync(current.PrincipalId, req.ProjectId.Value, AclRole.Member, ct))
        {
            return Forbid();
        }

        try
        {
            var created = await taskService.CreateTaskAsync(new CreateTaskInput(
                req.ProjectId,
                req.ProjectKey,
                req.Title,
                req.DescriptionMd,
                req.Emoji,
                req.StateId,
                req.InitialCategory,
                req.Priority,
                req.ParentTaskId,
                req.AssigneePrincipalId,
                req.CycleId), current.PrincipalId, ct);

            return await GetByIdOrKey(created.Id.ToString(), ct);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPatch("{idOrKey}")]
    public async Task<IActionResult> Update(string idOrKey, [FromBody] UpdateTaskRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        if (req.MoveToProjectId.HasValue &&
            !await accessService.HasProjectAccessAsync(current.PrincipalId, req.MoveToProjectId.Value, AclRole.Member, ct))
        {
            return Forbid();
        }

        var (ok, error, updated) = await taskService.UpdateTaskAsync(task, new UpdateTaskInput(
            req.Title,
            req.DescriptionMd,
            req.Emoji,
            req.StateId,
            req.TargetCategory,
            req.Resolution,
            req.Priority,
            req.SortOrder,
            req.AssigneePrincipalId,
            req.ClearAssignee,
            req.ParentTaskId,
            req.ClearParent,
            req.MoveToProjectId,
            req.NewShortKey,
            req.SummaryComment,
            req.IsAgentSummary), current.PrincipalId, ct);

        if (!ok || updated is null)
        {
            return BadRequest(new { error });
        }

        return await GetByIdOrKey(updated.Id.ToString(), ct);
    }

    [HttpPost("{idOrKey}/activities")]
    public async Task<IActionResult> AddComment(string idOrKey, [FromBody] AddCommentRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.ContentMd))
        {
            return BadRequest(new { error = "评论内容不能为空。" });
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        var activity = new TaskActivity
        {
            TaskId = task.Id,
            ActorPrincipalId = current.PrincipalId,
            Action = "COMMENTED",
            DetailMd = req.ContentMd.Trim(),
            IsAgentSummary = req.IsAgentSummary || current.Kind == PrincipalKind.Agent
        };

        db.TaskActivities.Add(activity);
        task.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return Ok(new
        {
            activity.Id,
            activity.TaskId,
            activity.ActorPrincipalId,
            ActorName = current.DisplayName,
            activity.Action,
            activity.DetailMd,
            activity.IsAgentSummary,
            activity.CreatedAt
        });
    }

    [HttpPost("{idOrKey}/projects/{projectId:guid}")]
    public async Task<IActionResult> MountProject(string idOrKey, Guid projectId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct) ||
            !await accessService.HasProjectAccessAsync(current.PrincipalId, projectId, AclRole.Member, ct))
        {
            return Forbid();
        }

        if (task.ProjectId != projectId &&
            !await db.ProjectTasks.AnyAsync(pt => pt.ProjectId == projectId && pt.TaskId == task.Id, ct))
        {
            db.ProjectTasks.Add(new ProjectTask { ProjectId = projectId, TaskId = task.Id });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{idOrKey}/projects/{projectId:guid}")]
    public async Task<IActionResult> UnmountProject(string idOrKey, Guid projectId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        var link = await db.ProjectTasks.FirstOrDefaultAsync(pt => pt.ProjectId == projectId && pt.TaskId == task.Id, ct);
        if (link is not null)
        {
            db.ProjectTasks.Remove(link);
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{idOrKey}")]
    public async Task<IActionResult> Delete(string idOrKey, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var task = await resolver.ResolveAsync(idOrKey, ct);
        if (task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Admin, ct))
        {
            return Forbid();
        }

        db.Tasks.Remove(task);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
