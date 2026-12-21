using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed record PrincipalContext(
    Guid PrincipalId,
    string DisplayName,
    PrincipalKind Kind,
    bool IsAuthenticatedViaToken);

public interface ICurrentPrincipalAccessor
{
    ValueTask<PrincipalContext> GetCurrentAsync(CancellationToken ct = default);
}

public sealed class HttpCurrentPrincipalAccessor(
    IHttpContextAccessor httpContextAccessor,
    IssuesDbContext db) : ICurrentPrincipalAccessor
{
    public static readonly Guid DefaultOwnerPrincipalId = Guid.Parse("01900000-0000-7000-8000-000000000001");
    public static readonly Guid DefaultAgentPrincipalId = Guid.Parse("01900000-0000-7000-8000-000000000002");
    public static readonly Guid CollaboratorAlicePrincipalId = Guid.Parse("01900000-0000-7000-8000-000000000003");

    private PrincipalContext? _cached;

    public async ValueTask<PrincipalContext> GetCurrentAsync(CancellationToken ct = default)
    {
        if (_cached is not null)
        {
            return _cached;
        }

        var ctx = httpContextAccessor.HttpContext;
        if (ctx is not null)
        {
            var rawToken = ExtractToken(ctx.Request);
            if (!string.IsNullOrWhiteSpace(rawToken))
            {
                var hash = HashToken(rawToken);
                var tokenRecord = await db.ApiTokens
                    .Include(t => t.Principal!)
                        .ThenInclude(p => p.UserProfile)
                    .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

                if (tokenRecord is not null &&
                    (!tokenRecord.ExpiresAt.HasValue || tokenRecord.ExpiresAt.Value > DateTimeOffset.UtcNow))
                {
                    tokenRecord.LastUsedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);

                    var p = tokenRecord.Principal!;
                    _cached = new PrincipalContext(
                        p.Id,
                        p.DisplayName,
                        p.UserProfile?.Kind ?? PrincipalKind.Agent,
                        true);
                    return _cached;
                }
            }

            if (ctx.Request.Headers.TryGetValue("X-Principal-Id", out var headerPrincipalId) &&
                Guid.TryParse(headerPrincipalId.FirstOrDefault(), out var requestedId))
            {
                var principal = await db.Principals
                    .AsNoTracking()
                    .Include(p => p.UserProfile)
                    .FirstOrDefaultAsync(p => p.Id == requestedId, ct);

                if (principal is not null)
                {
                    _cached = new PrincipalContext(
                        principal.Id,
                        principal.DisplayName,
                        principal.UserProfile?.Kind ?? PrincipalKind.Human,
                        false);
                    return _cached;
                }
            }
        }

        var fallback = await db.Principals
            .AsNoTracking()
            .Include(p => p.UserProfile)
            .OrderBy(p => p.Id == DefaultOwnerPrincipalId ? 0 : 1)
            .ThenBy(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (fallback is null)
        {
            _cached = new PrincipalContext(DefaultOwnerPrincipalId, "gzzchh", PrincipalKind.Human, false);
            return _cached;
        }

        _cached = new PrincipalContext(
            fallback.Id,
            fallback.DisplayName,
            fallback.UserProfile?.Kind ?? PrincipalKind.Human,
            false);
        return _cached;
    }

    public static string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexStringLower(bytes);
    }

    private static string? ExtractToken(HttpRequest request)
    {
        if (request.Headers.TryGetValue("Authorization", out var auth))
        {
            var val = auth.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(val) &&
                val.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return val["Bearer ".Length..].Trim();
            }
        }

        if (request.Headers.TryGetValue("X-Api-Key", out var apiKey))
        {
            return apiKey.FirstOrDefault()?.Trim();
        }

        return null;
    }
}
