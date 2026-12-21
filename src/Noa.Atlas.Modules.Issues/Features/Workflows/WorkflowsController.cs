using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

[ApiController]
[Route("api/workflows")]
public sealed class WorkflowsController(IssuesDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await db.Workflows
            .AsNoTracking()
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .OrderBy(w => w.CreatedAt)
            .Select(w => new
            {
                w.Id,
                w.Key,
                w.Name,
                w.Description,
                w.StrictTransitions,
                w.IsSystem,
                States = w.States.OrderBy(s => s.SortOrder).Select(s => new
                {
                    s.Id,
                    s.Name,
                    s.Category,
                    s.Color,
                    s.SortOrder,
                    s.IsDefault
                })
            })
            .ToListAsync(ct);

        return Ok(items);
    }
}
