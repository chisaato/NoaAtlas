using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

[ApiController]
[Route("api/workspaces/{workspaceId:guid}/groups")]
public sealed class WorkspaceGroupsController(
    WorkspaceGroupService groupService) : ControllerBase
{
    [HttpGet]
    [EndpointName("listWorkspaceGroups")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceMembersView, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<IReadOnlyList<WorkspaceGroupResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WorkspaceGroupResponse>>> List(Guid workspaceId, CancellationToken ct) =>
        Ok(await groupService.ListAsync(workspaceId, ct));

    [HttpPost]
    [EndpointName("createWorkspaceGroup")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceGroupsManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<WorkspaceGroupResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkspaceGroupResponse>> Create(
        Guid workspaceId,
        [FromBody] CreateWorkspaceGroupRequest req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await groupService.CreateAsync(workspaceId, authCtx.Principal.PrincipalId, req, ct);
        return ToResult(result);
    }

    [HttpPatch("{groupId:guid}")]
    [EndpointName("updateWorkspaceGroup")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceGroupsManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<WorkspaceGroupResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WorkspaceGroupResponse>> Update(
        Guid workspaceId,
        Guid groupId,
        [FromBody] UpdateWorkspaceGroupRequest req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await groupService.UpdateAsync(workspaceId, authCtx.Principal.PrincipalId, groupId, req, ct);
        return ToResult(result);
    }

    [HttpDelete("{groupId:guid}")]
    [EndpointName("deleteWorkspaceGroup")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceGroupsManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid workspaceId, Guid groupId, CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await groupService.DeleteAsync(workspaceId, authCtx.Principal.PrincipalId, groupId, ct);
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPut("{groupId:guid}/members/{principalId:guid}")]
    [EndpointName("addWorkspaceGroupMember")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceGroupsManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<WorkspaceGroupResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkspaceGroupResponse>> AddMember(
        Guid workspaceId,
        Guid groupId,
        Guid principalId,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await groupService.AddMemberAsync(workspaceId, authCtx.Principal.PrincipalId, groupId, principalId, ct);
        return ToResult(result);
    }

    [HttpDelete("{groupId:guid}/members/{principalId:guid}")]
    [EndpointName("removeWorkspaceGroupMember")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceGroupsManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveMember(
        Guid workspaceId,
        Guid groupId,
        Guid principalId,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await groupService.RemoveMemberAsync(workspaceId, authCtx.Principal.PrincipalId, groupId, principalId, ct);
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    private ActionResult<T> ToResult<T>(RbacOperationResult<T> result)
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
