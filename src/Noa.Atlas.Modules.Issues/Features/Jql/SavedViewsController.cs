using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Jql;

[ApiController]
[Route("api")]
[AllowAuthenticatedSelf]
public sealed class SavedViewsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    JqlCompiler jqlCompiler) : ControllerBase
{
    public sealed record ValidateJqlRequest(string? Jql);

    public sealed record JqlFieldSchemaDto(
        string Name,
        string ValueType,
        IReadOnlyList<string> Operators,
        bool SupportsEmpty);

    public sealed record JqlSchemaResponse(
        IReadOnlyList<string> Fields,
        IReadOnlyList<JqlFieldSchemaDto> FieldSchemas,
        IReadOnlyList<string> Functions);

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
        Guid WorkspaceId,
        string Name,
        string Jql,
        ViewDisplayType DisplayType,
        string ColumnAxis,
        string SwimlaneAxis,
        string Density,
        bool IsPinned,
        int SortOrder,
        DateTimeOffset CreatedAt);

    [HttpGet("jql/schema")]
    [EndpointName("getJqlSchema")]
    [ProducesResponseType(typeof(JqlSchemaResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public ActionResult<JqlSchemaResponse> GetJqlSchema()
    {
        var fieldSchemas = new JqlFieldSchemaDto[]
        {
            new("project", "string", ["=", "!=", "IN", "NOT IN"], false),
            new("key", "string", ["=", "!=", "~", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"], true),
            new("number", "number", ["=", "!=", ">", ">=", "<", "<=", "IN", "NOT IN"], false),
            new("title", "string", ["=", "!=", "~"], false),
            new("text", "string", ["=", "~", "IS EMPTY", "IS NOT EMPTY"], true),
            new("status", "string", ["=", "!=", "IN", "NOT IN"], false),
            new("category", "enum", ["=", "!=", "IN", "NOT IN"], false),
            new("resolution", "enum", ["=", "!=", "IN", "NOT IN"], false),
            new("priority", "enum", ["=", "!=", ">", ">=", "<", "<=", "IN", "NOT IN"], false),
            new("assignee", "principal", ["=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"], true),
            new("creator", "principal", ["=", "!=", "IN", "NOT IN"], false),
            new("cycle", "cycle", ["=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"], true),
            new("parent", "task", ["=", "!=", "IS EMPTY", "IS NOT EMPTY"], true),
            new("label", "label", ["=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"], true),
            new("isImplicit", "boolean", ["=", "!="], false),
            new("created", "datetime", ["=", "!=", ">", ">=", "<", "<="], false),
            new("updated", "datetime", ["=", "!=", ">", ">=", "<", "<="], false),
            new("closed", "datetime", ["=", "!=", ">", ">=", "<", "<=", "IS EMPTY", "IS NOT EMPTY"], true)
        };

        var functions = new[]
        {
            "isReady()", "inSubtree()", "linkedIssues()",
            "currentUser()", "membersOf()",
            "currentCycle()", "openSprints()", "futureSprints()", "closedSprints()",
            "now()", "startOfDay()", "endOfDay()", "startOfWeek()", "endOfWeek()", "startOfMonth()"
        };

        return Ok(new JqlSchemaResponse(JqlCompiler.SupportedFields, fieldSchemas, functions));
    }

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
            var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
            if (wsResult.InvalidIdentifier)
            {
                return BadRequest(new ApiErrorResponse("invalid_workspace_id", "工作空间标识必须为有效的 UUID。"));
            }
            await jqlCompiler.CompileAsync(req.Jql, current.PrincipalId, wsResult.Workspace?.Id, ct);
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
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<SavedViewResponse>>> ListViews(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<SavedViewResponse>());
        }

        var currentWorkspaceId = wsResult.Workspace.Id;
        var views = await db.SavedViews
            .AsNoTracking()
            .Where(v => v.OwnerPrincipalId == current.PrincipalId && v.WorkspaceId == currentWorkspaceId)
            .OrderBy(v => v.SortOrder)
            .ThenBy(v => v.CreatedAt)
            .Select(v => new SavedViewResponse(
                v.Id,
                v.WorkspaceId,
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
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SavedViewResponse>> CreateView([FromBody] UpsertViewRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "视图名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Forbid();
        }

        try
        {
            await jqlCompiler.CompileAsync(req.Jql, current.PrincipalId, wsResult.Workspace.Id, ct);
        }
        catch (JqlParseException ex)
        {
            return BadRequest(new SavedViewJqlErrorResponse("invalid_jql", ex.Message, ex.Line, ex.Column));
        }

        var view = new SavedView
        {
            WorkspaceId = wsResult.Workspace.Id,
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
            view.WorkspaceId,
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
