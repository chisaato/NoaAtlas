using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.Jql;

[ApiController]
[Route("api")]
public sealed class SavedViewsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    JqlCompiler jqlCompiler) : ControllerBase
{
    public sealed record ValidateJqlRequest(string? Jql);

    public sealed record JqlValidationResponse(bool Valid, IReadOnlyList<string> Fields);

    public sealed record JqlValidationErrorResponse(
        bool Valid,
        string Code,
        string Error,
        int Line,
        int Column,
        IReadOnlyList<string> Fields);

    public sealed record SavedViewJqlErrorResponse(
        string Code,
        string Error,
        int Line,
        int Column);

    public sealed record UpsertViewRequest(
        string Name,
        string? Jql,
        ViewDisplayType DisplayType = ViewDisplayType.List,
        string ColumnAxis = "category",
        string SwimlaneAxis = "none",
        string Density = "standard",
        bool IsPinned = false);

    public sealed record SavedViewResponse(
        Guid Id,
        string Name,
        string Jql,
        ViewDisplayType DisplayType,
        string ColumnAxis,
        string SwimlaneAxis,
        string Density,
        bool IsPinned,
        int SortOrder,
        DateTimeOffset CreatedAt);

    [HttpPost("jql/validate")]
    [EndpointName("validateJql")]
    [ProducesResponseType(typeof(JqlValidationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(JqlValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<JqlValidationResponse>> ValidateJql([FromBody] ValidateJqlRequest req, CancellationToken ct)
    {
        try
        {
            var current = await principalAccessor.GetCurrentAsync(ct);
            await jqlCompiler.CompileAsync(req.Jql, current.PrincipalId, ct);
            return Ok(new JqlValidationResponse(true, JqlCompiler.SupportedFields));
        }
        catch (JqlParseException ex)
        {
            return BadRequest(new JqlValidationErrorResponse(
                false,
                "invalid_jql",
                ex.Message,
                ex.Line,
                ex.Column,
                JqlCompiler.SupportedFields));
        }
    }

    [HttpGet("views")]
    [EndpointName("listViews")]
    [ProducesResponseType(typeof(IReadOnlyList<SavedViewResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<SavedViewResponse>>> ListViews(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var views = await db.SavedViews
            .AsNoTracking()
            .Where(v => v.OwnerPrincipalId == current.PrincipalId)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.CreatedAt)
            .Select(v => new SavedViewResponse(
                v.Id,
                v.Name,
                v.Jql,
                v.DisplayType,
                v.ColumnAxis,
                v.SwimlaneAxis,
                v.Density,
                v.IsPinned,
                v.SortOrder,
                v.CreatedAt))
            .ToListAsync(ct);

        return Ok(views);
    }

    [HttpPost("views")]
    [EndpointName("createView")]
    [ProducesResponseType(typeof(SavedViewResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(SavedViewJqlErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SavedViewResponse>> CreateView([FromBody] UpsertViewRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "视图名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        try
        {
            await jqlCompiler.CompileAsync(req.Jql, current.PrincipalId, ct);
        }
        catch (JqlParseException ex)
        {
            return BadRequest(new SavedViewJqlErrorResponse("invalid_jql", ex.Message, ex.Line, ex.Column));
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

        return Created($"/api/views/{view.Id}", new SavedViewResponse(
            view.Id,
            view.Name,
            view.Jql,
            view.DisplayType,
            view.ColumnAxis,
            view.SwimlaneAxis,
            view.Density,
            view.IsPinned,
            view.SortOrder,
            view.CreatedAt));
    }

    [HttpDelete("views/{id:guid}")]
    [EndpointName("deleteView")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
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
