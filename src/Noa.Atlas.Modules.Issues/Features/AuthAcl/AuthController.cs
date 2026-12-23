using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

[ApiController]
[Route("api")]
public sealed class AuthController(
    IssuesDbContext db,
    ICurrentPrincipalAccessor principalAccessor) : ControllerBase
{
    public sealed record CreateAgentRequest(string Username, string DisplayName, string? Email);
    public sealed record CreateTokenRequest(Guid? PrincipalId, string Name, int? ExpiresInDays);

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
    public async Task<IActionResult> ListPrincipals(CancellationToken ct)
    {
        var items = await db.Principals
            .AsNoTracking()
            .Include(p => p.UserProfile)
            .Include(p => p.GroupProfile)
            .OrderBy(p => p.Type)
            .ThenBy(p => p.DisplayName)
            .Select(p => new
            {
                p.Id,
                p.Type,
                p.DisplayName,
                Kind = p.UserProfile != null ? p.UserProfile.Kind : (PrincipalKind?)null,
                Username = p.UserProfile != null ? p.UserProfile.Username : null,
                AvatarUrl = p.UserProfile != null ? p.UserProfile.AvatarUrl : null,
                p.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(items);
    }

    [HttpPost("principals/agents")]
    public async Task<IActionResult> CreateAgent([FromBody] CreateAgentRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.DisplayName))
        {
            return BadRequest(new { error = "Username 和 DisplayName 不能为空。" });
        }

        var username = req.Username.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Username == username, ct))
        {
            return Conflict(new { error = $"用户名 '{username}' 已存在。" });
        }

        var email = string.IsNullOrWhiteSpace(req.Email) ? $"{username}@agent.local" : req.Email.Trim();
        var principal = new Principal
        {
            Type = PrincipalType.User,
            DisplayName = req.DisplayName.Trim(),
            UserProfile = new UserProfile
            {
                Username = username,
                Email = email,
                Kind = PrincipalKind.Agent
            }
        };

        db.Principals.Add(principal);
        await db.SaveChangesAsync(ct);

        return Created($"/api/principals/{principal.Id}", new
        {
            principal.Id,
            principal.Type,
            principal.DisplayName,
            Kind = PrincipalKind.Agent,
            Username = username
        });
    }

    [HttpGet("tokens")]
    public async Task<IActionResult> ListTokens([FromQuery] Guid? principalId, CancellationToken ct)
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
            .Select(t => new
            {
                t.Id,
                t.PrincipalId,
                t.Name,
                t.TokenPrefix,
                t.ExpiresAt,
                t.LastUsedAt,
                t.CreatedAt
            })
            .ToListAsync(ct);

        return Ok(tokens);
    }

    [HttpPost("tokens")]
    public async Task<IActionResult> CreateToken([FromBody] CreateTokenRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return BadRequest(new { error = "Token 名称不能为空。" });
        }

        var current = await principalAccessor.GetCurrentAsync(ct);
        var targetId = req.PrincipalId ?? current.PrincipalId;
        if (targetId != current.PrincipalId && !current.IsInstanceAdmin)
        {
            return Forbid();
        }

        if (!await db.Principals.AnyAsync(p => p.Id == targetId, ct))
        {
            return NotFound(new { error = "未找到目标主体。" });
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

        return Created($"/api/tokens/{token.Id}", new
        {
            token.Id,
            token.PrincipalId,
            token.Name,
            token.TokenPrefix,
            token.ExpiresAt,
            token.CreatedAt,
            PlainTextToken = plainToken
        });
    }

    [HttpDelete("tokens/{id:guid}")]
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
