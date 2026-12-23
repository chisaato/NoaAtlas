using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Tasks;

namespace Noa.Atlas.Modules.Issues.Features.StarMap;

[ApiController]
[Route("api")]
public sealed class StarMapController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    ProjectAccessService accessService,
    TaskIdentifierResolver resolver,
    StarMapService starMapService) : ControllerBase
{
    public sealed record CreateLinkRequest(string TargetIdOrKey, TaskLinkType LinkType = TaskLinkType.Blocks);

    [HttpGet("starmap")]
    public async Task<IActionResult> GetConstellation(
        [FromQuery] Guid? projectId,
        [FromQuery] Guid? cycleId,
        [FromQuery] string? rootTask,
        CancellationToken ct)
    {
        if (!projectId.HasValue && !cycleId.HasValue && string.IsNullOrWhiteSpace(rootTask))
        {
            return BadRequest(new { error = "星图查询必须指定范围（projectId、cycleId 或 rootTask）。" });
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var accessible = await accessService.GetAccessibleProjectIdsAsync(current.PrincipalId, AclRole.Viewer, ct);

        // 显式指定的项目必须可见，否则返回 403 而非静默空图
        if (projectId.HasValue && !accessible.Contains(projectId.Value))
        {
            return Forbid();
        }

        // 显式指定的 Cycle 必须存在，否则返回 404 而非静默空图
        if (cycleId.HasValue && !await db.Cycles.AnyAsync(c => c.Id == cycleId.Value, ct))
        {
            return NotFound(new { error = "指定的 Cycle 不存在。" });
        }

        Guid? rootId = null;
        if (!string.IsNullOrWhiteSpace(rootTask))
        {
            var resolved = await resolver.ResolveAsync(rootTask, ct);
            if (resolved is not null)
            {
                rootId = resolved.Id;
            }
        }

        var graph = await starMapService.BuildConstellationAsync(accessible, projectId, cycleId, rootId, ct);
        return Ok(graph);
    }

    [HttpPost("tasks/{idOrKey}/links")]
    public async Task<IActionResult> AddLink(string idOrKey, [FromBody] CreateLinkRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var source = await resolver.ResolveAsync(idOrKey, ct);
        var target = await resolver.ResolveAsync(req.TargetIdOrKey, ct);
        if (source is null || target is null)
        {
            return NotFound(new { error = "未找到源任务或目标任务。" });
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, source, AclRole.Member, ct) ||
            !await accessService.HasTaskAccessAsync(current.PrincipalId, target, AclRole.Member, ct))
        {
            return Forbid();
        }

        var (ok, error) = await starMapService.AddLinkAsync(source.Id, target.Id, req.LinkType, current.PrincipalId, ct);
        if (!ok)
        {
            return BadRequest(new { error });
        }

        return Ok(new
        {
            SourceTaskId = source.Id,
            TargetTaskId = target.Id,
            req.LinkType
        });
    }

    [HttpDelete("tasks/{idOrKey}/links")]
    public async Task<IActionResult> RemoveLink(
        string idOrKey,
        [FromQuery] string targetIdOrKey,
        [FromQuery] TaskLinkType linkType = TaskLinkType.Blocks,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var source = await resolver.ResolveAsync(idOrKey, ct);
        var target = await resolver.ResolveAsync(targetIdOrKey, ct);
        if (source is null || target is null)
        {
            return NotFound();
        }

        if (!await accessService.HasTaskAccessAsync(current.PrincipalId, source, AclRole.Member, ct))
        {
            return Forbid();
        }

        var removed = await starMapService.RemoveLinkAsync(source.Id, target.Id, linkType, ct);
        return removed ? NoContent() : NotFound();
    }
}
