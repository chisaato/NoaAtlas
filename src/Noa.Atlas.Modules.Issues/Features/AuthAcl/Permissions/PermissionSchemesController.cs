using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

[ApiController]
[Route("api")]
public sealed class PermissionSchemesController(
    PermissionSchemeService schemeService) : ControllerBase
{
    [HttpGet("permissions/catalog")]
    [EndpointName("getPermissionCatalog")]
    [AllowAuthenticatedSelf]
    [ProducesResponseType<PermissionCatalogResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public ActionResult<PermissionCatalogResponse> GetCatalog()
    {
        var map = (PermissionDefinition d) => new PermissionDefinitionResponse(
            d.Key,
            d.Scope,
            d.Category,
            d.CategoryLabel,
            d.Label,
            d.Description,
            d.RiskLevel,
            d.DefaultWorkspaceRoles,
            d.StandardProjectRoles);

        return Ok(new PermissionCatalogResponse(
            PermissionCatalog.WorkspacePermissions.Select(map).ToList(),
            PermissionCatalog.ProjectPermissions.Select(map).ToList()));
    }

    [HttpGet("workspaces/{workspaceId:guid}/permission-schemes")]
    [EndpointName("listPermissionSchemes")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceSchemesView, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<IReadOnlyList<PermissionSchemeResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PermissionSchemeResponse>>> List(Guid workspaceId, CancellationToken ct) =>
        Ok(await schemeService.ListAsync(workspaceId, ct));

    [HttpPost("workspaces/{workspaceId:guid}/permission-schemes")]
    [EndpointName("createPermissionScheme")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceSchemesManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<PermissionSchemeResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PermissionSchemeResponse>> Create(
        Guid workspaceId,
        [FromBody] CreatePermissionSchemeRequest req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await schemeService.CreateAsync(workspaceId, authCtx.Principal.PrincipalId, req, ct);
        return ToResult(result);
    }

    [HttpPost("workspaces/{workspaceId:guid}/permission-schemes/{schemeId:guid}/clone")]
    [EndpointName("clonePermissionScheme")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceSchemesManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<PermissionSchemeResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PermissionSchemeResponse>> Clone(
        Guid workspaceId,
        Guid schemeId,
        [FromBody] ClonePermissionSchemeRequest? req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await schemeService.CloneAsync(workspaceId, authCtx.Principal.PrincipalId, schemeId, req, ct);
        return ToResult(result);
    }

    [HttpPatch("workspaces/{workspaceId:guid}/permission-schemes/{schemeId:guid}")]
    [EndpointName("updatePermissionScheme")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceSchemesManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<PermissionSchemeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PermissionSchemeResponse>> Update(
        Guid workspaceId,
        Guid schemeId,
        [FromBody] UpdatePermissionSchemeRequest req,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await schemeService.UpdateAsync(workspaceId, authCtx.Principal.PrincipalId, schemeId, req, ct);
        return ToResult(result);
    }

    [HttpDelete("workspaces/{workspaceId:guid}/permission-schemes/{schemeId:guid}")]
    [EndpointName("deletePermissionScheme")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceSchemesManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid workspaceId, Guid schemeId, CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await schemeService.DeleteAsync(workspaceId, authCtx.Principal.PrincipalId, schemeId, ct);
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPost("workspaces/{workspaceId:guid}/permission-schemes/{schemeId:guid}/set-default")]
    [EndpointName("setDefaultPermissionScheme")]
    [RequireWorkspacePermission(AtlasPermissions.WorkspaceSchemesManage, AuthzResourceSource.RouteWorkspaceId, "workspaceId")]
    [ProducesResponseType<PermissionSchemeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PermissionSchemeResponse>> SetDefault(
        Guid workspaceId,
        Guid schemeId,
        CancellationToken ct)
    {
        var authCtx = HttpContext.GetAuthorizedContext()!;
        var result = await schemeService.SetDefaultAsync(workspaceId, authCtx.Principal.PrincipalId, schemeId, ct);
        return ToResult(result);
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
