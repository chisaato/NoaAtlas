using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Tasks;

namespace Noa.Atlas.Modules.Issues.Features.Cycles;

[ApiController]
[Route("api/cycles")]
public sealed class CyclesController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    ProjectAccessService accessService,
    TaskIdentifierResolver resolver) : ControllerBase
{
    public sealed record CreateCycleRequest(string Name, string? Goal, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, bool IsActive = true);
    public sealed record AddTaskToCycleRequest(string TaskIdOrKey);

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var accessible = await accessService.GetAccessibleProjectIdsAsync(current.PrincipalId, AclRole.Viewer, ct);

        var cycles = await db.Cycles
            .AsNoTracking()
            .OrderByDescending(c => c.IsActive)
            .ThenByDescending(c => c.CreatedAt)
            .Select(c => new
            {
                c.Id,
                c.OwnerPrincipalId,
                c.Name,
                c.Goal,
                c.StartsAt,
                c.EndsAt,
                c.IsActive,
                c.CreatedAt,
                TaskCount = c.Tasks.Count(ctItem =>
                    accessible.Contains(ctItem.Task!.ProjectId) ||
                    ctItem.Task.ProjectLinks.Any(pl => accessible.Contains(pl.ProjectId))),
                ClosedCount = c.Tasks.Count(ctItem =>
                    (accessible.Contains(ctItem.Task!.ProjectId) ||
                     ctItem.Task.ProjectLinks.Any(pl => accessible.Contains(pl.ProjectId))) &&
                    ctItem.Task.State!.Category == StateCategory.Closed)
            })
            .ToListAsync(ct);

        return Ok(cycles);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateCycleRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new { error = "Cycle 名称不能为空。" });
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var cycle = new Cycle
        {
            OwnerPrincipalId = current.PrincipalId,
            Name = req.Name.Trim(),
            Goal = req.Goal?.Trim(),
            StartsAt = req.StartsAt,
            EndsAt = req.EndsAt,
            IsActive = req.IsActive
        };

        db.Cycles.Add(cycle);
        await db.SaveChangesAsync(ct);

        // 新建的 Cycle 尚无任务，计数恒为 0；字段与 List 返回结构对齐
        return Created($"/api/cycles/{cycle.Id}", new
        {
            cycle.Id,
            cycle.OwnerPrincipalId,
            cycle.Name,
            cycle.Goal,
            cycle.StartsAt,
            cycle.EndsAt,
            cycle.IsActive,
            cycle.CreatedAt,
            TaskCount = 0,
            ClosedCount = 0
        });
    }

    [HttpPost("{cycleId:guid}/tasks")]
    public async Task<IActionResult> AddTask(Guid cycleId, [FromBody] AddTaskToCycleRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var cycle = await db.Cycles.FirstOrDefaultAsync(c => c.Id == cycleId, ct);
        var task = await resolver.ResolveAsync(req.TaskIdOrKey, ct);
        if (cycle is null || task is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, task, AclRole.Member, ct))
        {
            return Forbid();
        }

        if (!await db.CycleTasks.AnyAsync(x => x.CycleId == cycleId && x.TaskId == task.Id, ct))
        {
            db.CycleTasks.Add(new CycleTask { CycleId = cycleId, TaskId = task.Id, SortOrder = task.SortOrder });
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpDelete("{cycleId:guid}/tasks/{idOrKey}")]
    public async Task<IActionResult> RemoveTask(Guid cycleId, string idOrKey, CancellationToken ct)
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

        var link = await db.CycleTasks.FirstOrDefaultAsync(x => x.CycleId == cycleId && x.TaskId == task.Id, ct);
        if (link is not null)
        {
            db.CycleTasks.Remove(link);
            await db.SaveChangesAsync(ct);
        }

        return NoContent();
    }
}
