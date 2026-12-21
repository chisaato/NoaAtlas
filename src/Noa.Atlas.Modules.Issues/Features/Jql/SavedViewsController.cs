using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;

namespace Noa.Atlas.Modules.Issues.Features.Jql;

[ApiController]
[Route("api")]
public sealed class SavedViewsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    JqlCompiler jqlCompiler) : ControllerBase
{
    public sealed record ValidateJqlRequest(string? Jql);

    public sealed record UpsertViewRequest(
        string Name,
        string? Jql,
        ViewDisplayType DisplayType = ViewDisplayType.List,
        string ColumnAxis = "category",
        string SwimlaneAxis = "none",
        string Density = "standard",
        bool IsPinned = false);

    [HttpPost("jql/validate")]
    public async Task<IActionResult> ValidateJql([FromBody] ValidateJqlRequest req, CancellationToken ct)
    {
        try
        {
            var current = await principalAccessor.GetCurrentAsync(ct);
            await jqlCompiler.CompileAsync(req.Jql, current.PrincipalId, ct);
            return Ok(new { valid = true, fields = JqlCompiler.SupportedFields });
        }
        catch (JqlParseException ex)
        {
            return BadRequest(new
            {
                valid = false,
                error = ex.Message,
                line = ex.Line,
                column = ex.Column,
                fields = JqlCompiler.SupportedFields
            });
        }
    }

    [HttpGet("views")]
    public async Task<IActionResult> ListViews(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var views = await db.SavedViews
            .AsNoTracking()
            .Where(v => v.OwnerPrincipalId == current.PrincipalId)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.CreatedAt)
            .Select(v => new
            {
                v.Id,
                v.Name,
                v.Jql,
                v.DisplayType,
                v.ColumnAxis,
                v.SwimlaneAxis,
                v.Density,
                v.IsPinned,
                v.SortOrder,
                v.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(views);
    }

    [HttpPost("views")]
    public async Task<IActionResult> CreateView([FromBody] UpsertViewRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new { error = "视图名称不能为空。" });
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        try
        {
            await jqlCompiler.CompileAsync(req.Jql, current.PrincipalId, ct);
        }
        catch (JqlParseException ex)
        {
            return BadRequest(new { error = ex.Message, line = ex.Line, column = ex.Column });
        }

        var view = new SavedView
        {
            OwnerPrincipalId = current.PrincipalId,
            Name = req.Name.Trim(),
            Jql = req.Jql?.Trim() ?? string.Empty,
            DisplayType = req.DisplayType,
            ColumnAxis = req.ColumnAxis,
            SwimlaneAxis = req.SwimlaneAxis,
            Density = req.Density,
            IsPinned = req.IsPinned
        };

        db.SavedViews.Add(view);
        await db.SaveChangesAsync(ct);

        return Created($"/api/views/{view.Id}", new
        {
            view.Id,
            view.Name,
            view.Jql,
            view.DisplayType,
            view.ColumnAxis,
            view.SwimlaneAxis,
            view.Density,
            view.IsPinned,
            view.SortOrder,
            view.CreatedAt
        });
    }

    [HttpDelete("views/{id:guid}")]
    public async Task<IActionResult> DeleteView(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var view = await db.SavedViews.FirstOrDefaultAsync(v => v.Id == id && v.OwnerPrincipalId == current.PrincipalId, ct);
        if (view is null)
        {
            return NotFound();
        }

        db.SavedViews.Remove(view);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
