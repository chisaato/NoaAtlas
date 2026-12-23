using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

[ApiController]
[Route("api/workflows")]
public sealed class WorkflowsController(IssuesDbContext db) : ControllerBase
{
    public sealed record WorkflowStateResponse(
        Guid Id,
        string Name,
        StateCategory Category,
        string Color,
        int SortOrder,
        bool IsDefault);

    public sealed record WorkflowResponse(
        Guid Id,
        string Key,
        string Name,
        string? Description,
        bool StrictTransitions,
        bool IsSystem,
        IReadOnlyList<WorkflowStateResponse> States);

    [HttpGet]
    [EndpointName("listWorkflows")]
    [ProducesResponseType(typeof(IReadOnlyList<WorkflowResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<WorkflowResponse>>> List(CancellationToken ct)
    {
        var items = await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .OrderBy(w => w.CreatedAt)
            .Select(w => new WorkflowResponse(
                w.Id,
                w.Key,
                w.Name,
                w.Description,
                w.StrictTransitions,
                w.IsSystem,
                w.States.OrderBy(s => s.SortOrder)
                    .Select(s => new WorkflowStateResponse(
                        s.Id,
                        s.Name,
                        s.Category,
                        s.Color,
                        s.SortOrder,
                        s.IsDefault))
                    .ToList()))
            .ToListAsync(ct);

        return Ok(items);
    }
}
