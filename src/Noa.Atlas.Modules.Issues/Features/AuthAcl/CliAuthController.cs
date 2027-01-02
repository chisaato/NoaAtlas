using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api/auth/cli")]
[AllowAuthenticatedSelf]
public sealed partial class CliAuthController(
    IssuesDbContext db,
    JwtTokenService jwtTokenService,
    RefreshTokenService refreshTokenService,
    ICurrentPrincipalAccessor principalAccessor,
    TimeProvider timeProvider) : ControllerBase
{
    public const string ModeCallback = "callback";
    public const string ModeManual = "manual";
    private const int RequestLifetimeMinutes = 10;
    private const int ExchangeCodeLifetimeSeconds = 60;

    public sealed record CreateCliAuthRequestDto(
        string CodeChallenge,
        string CodeChallengeMethod,
        string State,
        string? RedirectUri,
        string? ClientName,
        string? CoAuthorName = null);

    public sealed record CliAuthRequestCreatedDto(
        Guid RequestId,
        string Mode,
        string? RedirectUri,
        string ClientName,
        DateTimeOffset ExpiresAt);

    public sealed record CliAuthRequestInfoDto(
        Guid RequestId,
        string Mode,
        string? RedirectUri,
        string ClientName,
        string Status,
        DateTimeOffset ExpiresAt,
        string? CoAuthorName = null);

    public sealed record ApproveCliAuthRequestDto(
        string? CoAuthorName = null);

    public sealed record CliAuthApproveResponseDto(
        string Mode,
        string Code,
        string State,
        string? CallbackUrl,
        DateTimeOffset ExpiresAt);

    public sealed record CliTokenExchangeRequestDto(
        string Code,
        string CodeVerifier);

    [GeneratedRegex("^[A-Za-z0-9_-]{43,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex Base64UrlChallengeRegex();

    [GeneratedRegex("^[A-Za-z0-9._~-]{43,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodeVerifierRegex();

    [AllowAnonymous]
    [HttpPost("authorize")]
    [EndpointName("createCliAuthRequest")]
    [ProducesResponseType<CliAuthRequestCreatedDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateAuthorizeRequest(
        [FromBody] CreateCliAuthRequestDto req,
        CancellationToken ct)
    {
        if (!string.Equals(req.CodeChallengeMethod, "S256", StringComparison.Ordinal))
        {
            return BadRequest(new ApiErrorResponse(
                "invalid_code_challenge_method",
                "仅支持 PKCE code_challenge_method=S256。"));
        }

        var challenge = req.CodeChallenge?.Trim() ?? string.Empty;
        if (!Base64UrlChallengeRegex().IsMatch(challenge))
        {
            return BadRequest(new ApiErrorResponse(
                "invalid_code_challenge",
                "code_challenge 必须为 43-128 位 Base64URL 字符串。"));
        }

        var state = req.State?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(state) || state.Length > 256)
        {
            return BadRequest(new ApiErrorResponse(
                "invalid_state",
                "state 不能为空且长度不能超过 256 个字符。"));
        }

        string? normalizedRedirectUri = null;
        string mode = ModeManual;
        if (!string.IsNullOrWhiteSpace(req.RedirectUri))
        {
            var rawRedirect = req.RedirectUri.Trim();
            if (!IsAllowedLoopbackCallback(rawRedirect))
            {
                return BadRequest(new ApiErrorResponse(
                    "invalid_redirect_uri",
                    "redirect_uri 仅允许 http://127.0.0.1:<port>/callback。"));
            }

            normalizedRedirectUri = rawRedirect;
            mode = ModeCallback;
        }

        var clientName = string.IsNullOrWhiteSpace(req.ClientName)
            ? "atlas CLI"
            : req.ClientName.Trim();
        if (clientName.Length > 128)
        {
            clientName = clientName[..128];
        }

        var rawCoAuthor = CoAuthorContextAccessor.NormalizeName(req.CoAuthorName);

        var now = timeProvider.GetUtcNow();
        var entity = new CliAuthRequest
        {
            Id = Guid.CreateVersion7(),
            CodeChallenge = challenge,
            CodeChallengeMethod = "S256",
            State = state,
            RedirectUri = normalizedRedirectUri,
            Mode = mode,
            ClientName = clientName,
            CoAuthorName = rawCoAuthor,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(RequestLifetimeMinutes)
        };

        db.CliAuthRequests.Add(entity);
        await db.SaveChangesAsync(ct);

        return StatusCode(StatusCodes.Status201Created, new CliAuthRequestCreatedDto(
            entity.Id,
            entity.Mode,
            entity.RedirectUri,
            entity.ClientName,
            entity.ExpiresAt));
    }

    [HttpGet("authorize/{requestId:guid}")]
    [EndpointName("getCliAuthRequest")]
    [ProducesResponseType<CliAuthRequestInfoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status410Gone)]
    public async Task<IActionResult> GetAuthorizeRequest(Guid requestId, CancellationToken ct)
    {
        var entity = await db.CliAuthRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == requestId, ct);

        if (entity is null)
        {
            return NotFound(new ApiErrorResponse("cli_auth_not_found", "未找到对应的 CLI 授权请求。"));
        }

        var now = timeProvider.GetUtcNow();
        if (entity.ExchangeCodeConsumedAt.HasValue)
        {
            return Conflict(new ApiErrorResponse("cli_auth_consumed", "该授权请求已完成兑换。"));
        }

        if (entity.DeniedAt.HasValue)
        {
            return Conflict(new ApiErrorResponse("cli_auth_denied", "该授权请求已被拒绝。"));
        }

        if (now >= entity.ExpiresAt)
        {
            return StatusCode(StatusCodes.Status410Gone,
                new ApiErrorResponse("cli_auth_expired", "该授权请求已过期，请在终端重新发起登录。"));
        }

        var status = entity.ApprovedAt.HasValue ? "approved" : "pending";
        return Ok(new CliAuthRequestInfoDto(
            entity.Id,
            entity.Mode,
            entity.RedirectUri,
            entity.ClientName,
            status,
            entity.ExpiresAt,
            entity.CoAuthorName));
    }

    [HttpPost("authorize/{requestId:guid}/approve")]
    [EndpointName("approveCliAuthRequest")]
    [ProducesResponseType<CliAuthApproveResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status410Gone)]
    public async Task<IActionResult> ApproveAuthorizeRequest(
        Guid requestId,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ApproveCliAuthRequestDto? req,
        CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var now = timeProvider.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var entity = await db.CliAuthRequests
            .FromSqlInterpolated($"SELECT * FROM issues.cli_auth_requests WHERE id = {requestId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (entity is null)
        {
            return NotFound(new ApiErrorResponse("cli_auth_not_found", "未找到对应的 CLI 授权请求。"));
        }

        if (entity.DeniedAt.HasValue)
        {
            return Conflict(new ApiErrorResponse("cli_auth_denied", "该授权请求已被拒绝。"));
        }

        if (entity.ExchangeCodeConsumedAt.HasValue)
        {
            return Conflict(new ApiErrorResponse("cli_auth_consumed", "该授权请求已完成兑换。"));
        }

        if (entity.ApprovedAt.HasValue)
        {
            return Conflict(new ApiErrorResponse("cli_auth_already_approved", "该授权请求已被确认，请勿重复操作。"));
        }

        if (now >= entity.ExpiresAt)
        {
            return StatusCode(StatusCodes.Status410Gone,
                new ApiErrorResponse("cli_auth_expired", "该授权请求已过期，请在终端重新发起登录。"));
        }

        var rawCode = RefreshTokenService.GenerateOpaqueToken();
        var codeExpiresAt = now.AddSeconds(ExchangeCodeLifetimeSeconds);

        entity.ApprovedByPrincipalId = current.PrincipalId;
        entity.ApprovedAt = now;
        entity.ExchangeCodeHash = RefreshTokenService.HashOpaqueToken(rawCode);
        entity.ExchangeCodeExpiresAt = codeExpiresAt;
        if (req is not null)
        {
            entity.CoAuthorName = CoAuthorContextAccessor.NormalizeName(req.CoAuthorName);
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        string? callbackUrl = null;
        if (entity.Mode == ModeCallback && !string.IsNullOrEmpty(entity.RedirectUri))
        {
            callbackUrl = $"{entity.RedirectUri}?code={Uri.EscapeDataString(rawCode)}&state={Uri.EscapeDataString(entity.State)}";
        }

        return Ok(new CliAuthApproveResponseDto(
            entity.Mode,
            rawCode,
            entity.State,
            callbackUrl,
            codeExpiresAt));
    }

    [HttpPost("authorize/{requestId:guid}/deny")]
    [EndpointName("denyCliAuthRequest")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DenyAuthorizeRequest(Guid requestId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var entity = await db.CliAuthRequests
            .FromSqlInterpolated($"SELECT * FROM issues.cli_auth_requests WHERE id = {requestId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (entity is null)
        {
            return NotFound(new ApiErrorResponse("cli_auth_not_found", "未找到对应的 CLI 授权请求。"));
        }

        if (entity.ExchangeCodeConsumedAt.HasValue)
        {
            return Conflict(new ApiErrorResponse("cli_auth_consumed", "该授权请求已完成兑换，无法拒绝。"));
        }

        if (!entity.DeniedAt.HasValue)
        {
            entity.DeniedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("token")]
    [EndpointName("exchangeCliAuthCode")]
    [ProducesResponseType<AuthSessionController.AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiErrorResponse>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExchangeToken(
        [FromBody] CliTokenExchangeRequestDto req,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.CodeVerifier))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "缺少 code 或 code_verifier。"));
        }

        var now = timeProvider.GetUtcNow();
        var codeHash = RefreshTokenService.HashOpaqueToken(req.Code);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var entity = await db.CliAuthRequests
            .FromSqlInterpolated($"SELECT * FROM issues.cli_auth_requests WHERE exchange_code_hash = {codeHash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (entity is null)
        {
            return Unauthorized(new ApiErrorResponse("invalid_grant", "授权码无效。"));
        }

        if (entity.DeniedAt.HasValue)
        {
            return Unauthorized(new ApiErrorResponse("invalid_grant", "授权请求已被拒绝。"));
        }

        if (entity.ExchangeCodeConsumedAt.HasValue)
        {
            return Unauthorized(new ApiErrorResponse("invalid_grant", "授权码已被使用。"));
        }

        if (!entity.ExchangeCodeExpiresAt.HasValue || now >= entity.ExchangeCodeExpiresAt.Value || now >= entity.ExpiresAt)
        {
            return Unauthorized(new ApiErrorResponse("invalid_grant", "授权码已过期。"));
        }

        if (!VerifyPkceS256(req.CodeVerifier.Trim(), entity.CodeChallenge))
        {
            return Unauthorized(new ApiErrorResponse("invalid_grant", "PKCE code_verifier 校验失败。"));
        }

        if (!entity.ApprovedByPrincipalId.HasValue)
        {
            return Unauthorized(new ApiErrorResponse("invalid_grant", "授权请求尚未确认。"));
        }

        var principal = await db.Principals
            .Include(p => p.UserProfile)
            .FirstOrDefaultAsync(p => p.Id == entity.ApprovedByPrincipalId.Value, ct);

        if (principal?.UserProfile is null || principal.UserProfile.IsDisabled)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ApiErrorResponse("user_disabled", "目标账号已停用或不存在。"));
        }

        entity.ExchangeCodeConsumedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var userAgent = Request.Headers.UserAgent.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            userAgent = entity.ClientName;
        }

        var refresh = await refreshTokenService.IssueFamilyAsync(
            principal.Id,
            userAgent,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            ct);
        var access = jwtTokenService.Issue(principal, principal.UserProfile, refresh.FamilyId);

        return Ok(new AuthSessionController.AuthSessionResponse(
            access.Token,
            access.ExpiresAt,
            refresh.Token,
            refresh.ExpiresAt,
            AuthSessionController.ToUserDto(principal, principal.UserProfile),
            entity.CoAuthorName));
    }

    internal static bool IsAllowedLoopbackCallback(string rawUri)
    {
        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
               && string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal)
               && !uri.IsDefaultPort
               && uri.Port is >= 1 and <= 65535
               && string.IsNullOrEmpty(uri.UserInfo)
               && string.Equals(uri.AbsolutePath, "/callback", StringComparison.Ordinal)
               && string.IsNullOrEmpty(uri.Query)
               && string.IsNullOrEmpty(uri.Fragment);
    }

    internal static bool VerifyPkceS256(string codeVerifier, string expectedChallenge)
    {
        if (!CodeVerifierRegex().IsMatch(codeVerifier))
        {
            return false;
        }

        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        var computed = Convert.ToBase64String(hash)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var a = Encoding.ASCII.GetBytes(computed);
        var b = Encoding.ASCII.GetBytes(expectedChallenge);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
