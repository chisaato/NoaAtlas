using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Npgsql;

namespace Noa.Atlas.Modules.Issues.Features.Projects;

[ApiController]
[Route("api/projects")]
public sealed class ProjectStarsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    ProjectAccessService accessService) : ControllerBase
{
    public sealed record ProjectStarStatusResponse(Guid ProjectId, bool IsStarred);

    [HttpPut("{id:guid}/star")]
    [EndpointName("starProject")]
    [ProducesResponseType(typeof(ProjectStarStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectStarStatusResponse>> Star(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var exists = await db.Projects.AsNoTracking().AnyAsync(p => p.Id == id, ct);
        if (!exists)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
        }

        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Viewer, ct))
        {
            return Forbid();
        }

        var alreadyStarred = await db.ProjectStars
            .AsNoTracking()
            .AnyAsync(s => s.PrincipalId == current.PrincipalId && s.ProjectId == id, ct);

        if (!alreadyStarred)
        {
            db.ProjectStars.Add(new ProjectStar
            {
                PrincipalId = current.PrincipalId,
                ProjectId = id
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // 并发重复星标按幂等成功处理
            }
        }

        return Ok(new ProjectStarStatusResponse(id, true));
    }

    [HttpDelete("{id:guid}/star")]
    [EndpointName("unstarProject")]
    [ProducesResponseType(typeof(ProjectStarStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProjectStarStatusResponse>> Unstar(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var exists = await db.Projects.AsNoTracking().AnyAsync(p => p.Id == id, ct);
        if (!exists)
        {
            return NotFound(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
        }

        if (!await accessService.HasProjectAccessAsync(current.PrincipalId, id, AclRole.Viewer, ct))
        {
            return Forbid();
        }

        var star = await db.ProjectStars
            .FirstOrDefaultAsync(s => s.PrincipalId == current.PrincipalId && s.ProjectId == id, ct);

        if (star is not null)
        {
            db.ProjectStars.Remove(star);
            await db.SaveChangesAsync(ct);
        }

        return Ok(new ProjectStarStatusResponse(id, false));
    }
}
