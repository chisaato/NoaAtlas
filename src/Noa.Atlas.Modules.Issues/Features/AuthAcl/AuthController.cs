using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api")]
[AllowAuthenticatedSelf]
public sealed class AuthController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    ProjectAccessService accessService) : ControllerBase
{
    public sealed record CreateAgentRequest(string Username, string DisplayName, string? Email);
    public sealed record CreateTokenRequest(Guid? PrincipalId, string Name, int? ExpiresInDays);

    public sealed record PrincipalItemResponse(
        Guid Id,
        PrincipalType Type,
        string DisplayName,
        PrincipalKind? Kind,
        string? Username,
        string? AvatarUrl,
        DateTimeOffset CreatedAt);

    public sealed record PrincipalLookupResponse(
        Guid PrincipalId,
        string DisplayName,
        string? Username,
        PrincipalKind? Kind);

    public sealed record AgentPrincipalResponse(
        Guid Id,
        PrincipalType Type,
        string DisplayName,
        PrincipalKind Kind,
        string Username);

    public sealed record ApiTokenItemResponse(
        Guid Id,
        Guid PrincipalId,
        string Name,
        string TokenPrefix,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? LastUsedAt,
        DateTimeOffset CreatedAt);

    public sealed record CreatedApiTokenResponse(
        Guid Id,
        Guid PrincipalId,
        string Name,
        string TokenPrefix,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset CreatedAt,
        string PlainTextToken);

    [HttpGet("me")]
    [EndpointName("getMe")]
    [ProducesResponseType(typeof(PrincipalContext), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PrincipalContext>> Me(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        return Ok(current);
    }

    [HttpGet("principals")]
    [EndpointName("listPrincipals")]
    [ProducesResponseType(typeof(IReadOnlyList<PrincipalItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PrincipalItemResponse>>> ListPrincipals(CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }

        IQueryable<Principal> query = db.Principals
            .AsNoTracking()
            .Include(p => p.UserProfile)
            .Include(p => p.GroupProfile);

        if (wsResult.Workspace is not null)
        {
            var wsId = wsResult.Workspace.Id;
            if (wsResult.Role == WorkspaceRole.Guest)
            {
                var collaboratorIds = await accessService.GetSharedCollaboratorIdsAsync(current.PrincipalId, wsId, ct);
                query = query.Where(p => collaboratorIds.Contains(p.Id));
            }
            else
            {
                var memberIds = await db.WorkspaceMembers
                    .AsNoTracking()
                    .Where(m => m.WorkspaceId == wsId)
                    .Select(m => m.PrincipalId)
                    .ToListAsync(ct);
                query = query.Where(p => memberIds.Contains(p.Id));
            }
        }

        var items = await query
            .OrderBy(p => p.Type)
            .ThenBy(p => p.DisplayName)
            .Select(p => new PrincipalItemResponse(
                p.Id,
                p.Type,
                p.DisplayName,
                p.UserProfile != null ? p.UserProfile.Kind : (PrincipalKind?)null,
                p.UserProfile != null ? p.UserProfile.Username : null,
                p.UserProfile != null ? p.UserProfile.AvatarUrl : null,
                p.CreatedAt))
            .ToListAsync(ct);

        return Ok(items);
    }

    [HttpGet("principals/lookup")]
    [EndpointName("lookupPrincipal")]
    [ProducesResponseType(typeof(PrincipalLookupResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PrincipalLookupResponse>> LookupPrincipal(
        [FromQuery] string? q,
        CancellationToken ct = default)
    {
        _ = await principalAccessor.GetCurrentAsync(ct);
        if (string.IsNullOrWhiteSpace(q))
        {
            return NotFound(new ApiErrorResponse("principal_not_found", "未找到匹配的活跃用户。"));
        }

        var normalized = q.Trim().ToLowerInvariant();
        var usernameCandidate = normalized.StartsWith('@') && normalized.IndexOf('@', 1) < 0
            ? normalized[1..]
            : normalized;
        if (string.IsNullOrWhiteSpace(usernameCandidate))
        {
            return NotFound(new ApiErrorResponse("principal_not_found", "未找到匹配的活跃用户。"));
        }

        Guid? parsedId = Guid.TryParse(normalized, out var gid) ? gid : null;
        var match = await db.Principals
            .AsNoTracking()
            .Where(p => p.Type == PrincipalType.User &&
                        p.UserProfile != null &&
                        !p.UserProfile.IsDisabled &&
                        ((parsedId.HasValue && p.Id == parsedId.Value) ||
                         (p.UserProfile.Kind == PrincipalKind.Human &&
                          (p.UserProfile.Username.ToLower() == usernameCandidate ||
                           (p.UserProfile.Email != null && p.UserProfile.Email.ToLower() == normalized)))))
            .Select(p => new PrincipalLookupResponse(
                p.Id,
                p.DisplayName,
                p.UserProfile!.Username,
                p.UserProfile.Kind))
            .FirstOrDefaultAsync(ct);

        if (match is null)
        {
            return NotFound(new ApiErrorResponse("principal_not_found", "未找到匹配的用户。"));
        }

        return Ok(match);
    }

    [HttpPost("principals/agents")]
    [EndpointName("createAgent")]
    [ProducesResponseType(typeof(AgentPrincipalResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AgentPrincipalResponse>> CreateAgent([FromBody] CreateAgentRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.DisplayName))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "Username 和 DisplayName 不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(this) is { } wsError)
        {
            return wsError;
        }
        if (wsResult.Workspace is not null && wsResult.Role.HasValue && wsResult.Role.Value < WorkspaceRole.Member)
        {
            return Forbid();
        }

        var username = req.Username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new ApiErrorResponse("username_conflict", $"用户名 '{username}' 已存在。"));
        }

        var email = string.IsNullOrWhiteSpace(req.Email)
            ? $"{username}@agent.local"
            : UserProvisioningService.NormalizeEmail(req.Email);
        var principal = new Principal
        {
            Id = Guid.CreateVersion7(),
            Type = PrincipalType.User,
            DisplayName = req.DisplayName.Trim(),
            UserProfile = new UserProfile
            {
                Username = username,
                Email = email,
                Kind = PrincipalKind.Agent
            }
        };
        principal.UserProfile.PrincipalId = principal.Id;

        db.Principals.Add(principal);
        if (wsResult.Workspace is not null)
        {
            db.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = wsResult.Workspace.Id,
                PrincipalId = principal.Id,
                Role = WorkspaceRole.Member,
                InvitedByPrincipalId = current.PrincipalId,
                JoinedAt = DateTimeOffset.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);

        return Created($"/api/principals/{principal.Id}", new AgentPrincipalResponse(
            principal.Id,
            principal.Type,
            principal.DisplayName,
            PrincipalKind.Agent,
            username));
    }

    [HttpGet("tokens")]
    [EndpointName("listTokens")]
    [ProducesResponseType(typeof(IReadOnlyList<ApiTokenItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<ApiTokenItemResponse>>> ListTokens([FromQuery] Guid? principalId, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var targetId = principalId ?? current.PrincipalId;
        if (targetId != current.PrincipalId && !current.IsInstanceAdmin)
        {
            return Forbid();
        }

        var tokens = await db.ApiTokens
            .AsNoTracking()
            .Where(t => t.PrincipalId == targetId)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new ApiTokenItemResponse(
                t.Id,
                t.PrincipalId,
                t.Name,
                t.TokenPrefix,
                t.ExpiresAt,
                t.LastUsedAt,
                t.CreatedAt))
            .ToListAsync(ct);

        return Ok(tokens);
    }

    [HttpPost("tokens")]
    [EndpointName("createToken")]
    [ProducesResponseType(typeof(CreatedApiTokenResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CreatedApiTokenResponse>> CreateToken([FromBody] CreateTokenRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new ApiErrorResponse("invalid_request", "Token 名称不能为空。"));
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var targetId = req.PrincipalId ?? current.PrincipalId;
        if (targetId != current.PrincipalId && !current.IsInstanceAdmin)
        {
            return Forbid();
        }

        if (!await db.Principals.AnyAsync(p => p.Id == targetId, ct))
        {
            return NotFound(new ApiErrorResponse("principal_not_found", "未找到目标主体。"));
        }

        var secretBytes = RandomNumberGenerator.GetBytes(24);
        var plainToken = $"noa_{Convert.ToHexStringLower(secretBytes)}";
        var token = new ApiToken
        {
            PrincipalId = targetId,
            Name = req.Name.Trim(),
            TokenHash = HttpCurrentPrincipalAccessor.HashToken(plainToken),
            TokenPrefix = plainToken[..12],
            ExpiresAt = req.ExpiresInDays.HasValue
                ? DateTimeOffset.UtcNow.AddDays(req.ExpiresInDays.Value)
                : null
        };

        db.ApiTokens.Add(token);
        await db.SaveChangesAsync(ct);

        return Created($"/api/tokens/{token.Id}", new CreatedApiTokenResponse(
            token.Id,
            token.PrincipalId,
            token.Name,
            token.TokenPrefix,
            token.ExpiresAt,
            token.CreatedAt,
            plainToken));
    }

    [HttpDelete("tokens/{id:guid}")]
    [EndpointName("revokeToken")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeToken(Guid id, CancellationToken ct)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var token = await db.ApiTokens.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (token is null)
        {
            return NotFound();
        }

        if (token.PrincipalId != current.PrincipalId && !current.IsInstanceAdmin)
        {
            return Forbid();
        }

        db.ApiTokens.Remove(token);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
