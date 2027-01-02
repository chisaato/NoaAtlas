using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

[ApiController]
[Route("api/labels")]
public sealed class LabelsController(
    TaskLabelsService labelsService,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    WorkspaceAdminGuard adminGuard) : ControllerBase
{
    [HttpGet]
    [EndpointName("listLabels")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(typeof(IReadOnlyList<TaskLabelResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<TaskLabelResponse>>> List(
        [FromQuery] Guid? projectId = null,
        [FromQuery] Guid? labelSetId = null,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<TaskLabelResponse>());
        }

        var result = await labelsService.ListAsync(current.PrincipalId, wsResult.Workspace.Id, projectId, labelSetId, ct);
        return ToActionResult(result);
    }

    [HttpPost]
    [EndpointName("createLabel")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceLabelsManage)]
    [ProducesResponseType(typeof(TaskLabelResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskLabelResponse>> Create([FromBody] CreateLabelRequest req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await adminGuard.RequireAdminAsync(this, ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await labelsService.CreateAsync(workspaceId, req, ct);
        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }

        return Created($"/api/labels/{result.Value!.Id}", result.Value);
    }

    [HttpPatch("{id:guid}")]
    [EndpointName("updateLabel")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(typeof(TaskLabelResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TaskLabelResponse>> Update(Guid id, [FromBody] UpdateLabelRequest req, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var result = await labelsService.UpdateAsync(current.PrincipalId, id, req, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [EndpointName("deleteLabel")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var result = await labelsService.DeleteAsync(current.PrincipalId, id, ct);
        if (result.IsForbidden)
        {
            return Forbid();
        }
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    private ActionResult<T> ToActionResult<T>(LabelOperationResult<T> result)
    {
        if (!result.Succeeded)
        {
            return ToErrorResult(result);
        }
        return Ok(result.Value);
    }

    private ActionResult ToErrorResult<T>(LabelOperationResult<T> result)
    {
        if (result.IsForbidden)
        {
            return Forbid();
        }
        return StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }
}
