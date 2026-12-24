using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

[ApiController]
[Route("api/workflows")]
public sealed class WorkflowsController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext) : ControllerBase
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
        Guid? WorkspaceId,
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
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WorkflowResponse>>> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.NotFound)
        {
            return NotFound(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
        }
        if (wsResult.Forbidden)
        {
            return Forbid();
        }

        Guid? currentWorkspaceId = wsResult.Workspace?.Id;
        var items = await db.Workflows
            .AsNoTracking()
            .Where(w => w.WorkspaceId == null || (currentWorkspaceId.HasValue && w.WorkspaceId == currentWorkspaceId.Value))
            .Include(w => w.States.OrderBy(s => s.SortOrder))
            .OrderBy(w => w.CreatedAt)
            .Select(w => new WorkflowResponse(
                w.Id,
                w.WorkspaceId,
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
