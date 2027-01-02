using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api/auth")]
[AllowAuthenticatedSelf]
public sealed class OidcController(
    OidcAuthFlowService oidcFlowService,
    ICurrentPrincipalAccessor principalAccessor) : ControllerBase
{
    public sealed record LinkStartRequest(string? ReturnUrl);
    public sealed record ExchangeRequest(string Code);
    public sealed record LinkExistingRequest(string Ticket, string Login, string Password);

    [AllowAnonymous]
    [HttpGet("oidc/{provider}/login")]
    [EndpointName("startOidcLogin")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> LoginStart(
        string provider,
        [FromQuery] string? returnUrl,
        CancellationToken ct)
    {
        var result = await oidcFlowService.StartFlowAsync(provider, "Login", null, returnUrl, BuildRequestContext(), ct);
        return result.Succeeded
            ? Redirect(result.Value!)
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [HttpPost("oidc/{provider}/link/start")]
    [EndpointName("startOidcLink")]
    [ProducesResponseType<OidcLinkStartResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OidcLinkStartResponse>> LinkStart(
        string provider,
        [FromBody] LinkStartRequest? req,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var result = await oidcFlowService.StartFlowAsync(provider, "Link", current.PrincipalId, req?.ReturnUrl, BuildRequestContext(), ct);
        return result.Succeeded
            ? Ok(new OidcLinkStartResponse(result.Value!))
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    [AllowAnonymous]
    [HttpGet("oidc/{provider}/callback")]
    [EndpointName("oidcCallback")]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> Callback(
        string provider,
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken ct)
    {
        var redirectUrl = await oidcFlowService.HandleCallbackAsync(provider, code, state, error, BuildRequestContext(), ct);
        return Redirect(redirectUrl);
    }

    [AllowAnonymous]
    [HttpPost("oidc/exchange")]
    [EndpointName("exchangeOidcCode")]
    [ProducesResponseType<OidcExchangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<OidcExchangeResponse>> Exchange([FromBody] ExchangeRequest req, CancellationToken ct)
    {
        var result = await oidcFlowService.ExchangeCodeAsync(req.Code, BuildRequestContext(), ct);
        return ToActionResult(result);
    }

    [AllowAnonymous]
    [HttpPost("oidc/link-existing")]
    [EndpointName("linkExistingAccountWithOidc")]
    [ProducesResponseType<AuthSessionController.AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthSessionController.AuthSessionResponse>> LinkExisting([FromBody] LinkExistingRequest req, CancellationToken ct)
    {
        var result = await oidcFlowService.LinkExistingAsync(req.Ticket, req.Login, req.Password, BuildRequestContext(), ct);
        return ToActionResult(result);
    }

    [AllowAnonymous]
    [HttpPost("oidc/create-user")]
    [EndpointName("createUserFromOidc")]
    [ProducesResponseType<AuthSessionController.AuthSessionResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthSessionController.AuthSessionResponse>> CreateUserFromOidc([FromBody] CreateUserFromOidcRequest req, CancellationToken ct)
    {
        var result = await oidcFlowService.CreateUserFromOidcAsync(req, BuildRequestContext(), ct);
        return ToActionResult(result);
    }

    [HttpGet("identities")]
    [EndpointName("listExternalIdentities")]
    [ProducesResponseType<ExternalIdentityListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ExternalIdentityListResponse>> ListIdentities(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var response = await oidcFlowService.ListIdentitiesAsync(current.PrincipalId, current.HasPassword, ct);
        return Ok(response);
    }

    [HttpDelete("identities/{id:guid}")]
    [EndpointName("unlinkExternalIdentity")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UnlinkIdentity(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var result = await oidcFlowService.UnlinkIdentityAsync(current.PrincipalId, id, ct);
        return result.Succeeded
            ? NoContent()
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
    }

    private OidcRequestContext BuildRequestContext() =>
        new(
            Request.Scheme,
            Request.Host.Value ?? string.Empty,
            Request.Headers.UserAgent.FirstOrDefault(),
            HttpContext.Connection.RemoteIpAddress?.ToString());

    private ActionResult<T> ToActionResult<T>(OidcFlowResult<T> result) =>
        result.Succeeded
            ? StatusCode(result.StatusCode, result.Value)
            : StatusCode(result.StatusCode, new ApiErrorResponse(result.ErrorCode!, result.ErrorMessage!));
}
