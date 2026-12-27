using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

[ApiController]
[Route("api/workflows")]
public sealed class WorkflowsController(
    WorkflowTemplateService templateService,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    WorkspaceAccessService workspaceAccess) : ControllerBase
{
    [HttpGet]
    [EndpointName("listWorkflows")]
    [ProducesResponseType(typeof(IReadOnlyList<WorkflowResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WorkflowResponse>>> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }

        var items = await templateService.ListAsync(wsResult.Workspace?.Id, ct);
        return Ok(items);
    }

    [HttpPost]
    [EndpointName("createWorkflow")]
    [ProducesResponseType(typeof(WorkflowResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkflowResponse>> Create([FromBody] CreateWorkflowRequest req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await templateService.CreateAsync(workspaceId, req, ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/clone")]
    [EndpointName("cloneWorkflow")]
    [ProducesResponseType(typeof(WorkflowResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkflowResponse>> Clone(Guid id, [FromBody] CloneWorkflowRequest? req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await templateService.CloneAsync(workspaceId, id, req, ct);
        return ToActionResult(result);
    }

    [HttpPatch("{id:guid}")]
    [EndpointName("updateWorkflow")]
    [ProducesResponseType(typeof(WorkflowResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(WorkflowStateInUseConflictResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkflowResponse>> Update(Guid id, [FromBody] UpdateWorkflowRequest req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await templateService.UpdateAsync(workspaceId, id, req, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [EndpointName("deleteWorkflow")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await templateService.DeleteAsync(workspaceId, id, ct);
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPost("{id:guid}/set-default")]
    [EndpointName("setDefaultWorkflow")]
    [ProducesResponseType(typeof(WorkflowResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkflowResponse>> SetDefault(Guid id, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await templateService.SetDefaultAsync(workspaceId, id, ct);
        return ToActionResult(result);
    }

    private async Task<(Guid WorkspaceId, ActionResult? Error)> RequireWorkspaceAdminAsync(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return (Guid.Empty, wsError);
        }
        if (wsResult.Workspace is null)
        {
            return (Guid.Empty, Forbid());
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(current.PrincipalId, wsResult.Workspace.Id, WorkspaceRole.Admin, ct))
        {
            return (Guid.Empty, Forbid());
        }

        return (wsResult.Workspace.Id, null);
    }

    private ActionResult<T> ToActionResult<T>(WorkflowOperationResult<T> result)
    {
        if (result.StateInUseConflict is not null)
        {
            return Conflict(result.StateInUseConflict);
        }

        if (!result.Succeeded)
        {
            return StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
        }

        return result.StatusCode == StatusCodes.Status201Created
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : Ok(result.Value);
    }
}
