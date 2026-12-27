using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.Labels;

[ApiController]
[Route("api/label-sets")]
public sealed class LabelSetsController(
    LabelSetService labelSetService,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    WorkspaceAccessService workspaceAccess) : ControllerBase
{
    [HttpGet]
    [EndpointName("listLabelSets")]
    [ProducesResponseType(typeof(IReadOnlyList<LabelSetResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<LabelSetResponse>>> List(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is null)
        {
            return Ok(Array.Empty<LabelSetResponse>());
        }

        var items = await labelSetService.ListAsync(wsResult.Workspace.Id, ct);
        return Ok(items);
    }

    [HttpPost]
    [EndpointName("createLabelSet")]
    [ProducesResponseType(typeof(LabelSetResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LabelSetResponse>> Create([FromBody] CreateLabelSetRequest req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await labelSetService.CreateAsync(workspaceId, req, ct);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/clone")]
    [EndpointName("cloneLabelSet")]
    [ProducesResponseType(typeof(LabelSetResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LabelSetResponse>> Clone(Guid id, [FromBody] CloneLabelSetRequest? req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await labelSetService.CloneAsync(workspaceId, id, req, ct);
        return ToActionResult(result);
    }

    [HttpPatch("{id:guid}")]
    [EndpointName("updateLabelSet")]
    [ProducesResponseType(typeof(LabelSetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LabelSetResponse>> Update(Guid id, [FromBody] UpdateLabelSetRequest req, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await labelSetService.UpdateAsync(workspaceId, id, req, ct);
        return ToActionResult(result);
    }

    [HttpDelete("{id:guid}")]
    [EndpointName("deleteLabelSet")]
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

        var result = await labelSetService.DeleteAsync(workspaceId, id, ct);
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPost("{id:guid}/set-default")]
    [EndpointName("setDefaultLabelSet")]
    [ProducesResponseType(typeof(LabelSetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<LabelSetResponse>> SetDefault(Guid id, CancellationToken ct)
    {
        var (workspaceId, errorResult) = await RequireWorkspaceAdminAsync(ct);
        if (errorResult is not null)
        {
            return errorResult;
        }

        var result = await labelSetService.SetDefaultAsync(workspaceId, id, ct);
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

    private ActionResult<T> ToActionResult<T>(LabelSetOperationResult<T> result)
    {
        if (!result.Succeeded)
        {
            return StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
        }

        return result.StatusCode == StatusCodes.Status201Created
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : Ok(result.Value);
    }
}
