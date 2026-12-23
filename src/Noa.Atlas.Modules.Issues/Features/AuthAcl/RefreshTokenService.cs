using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed record IssuedRefreshToken(
    Guid Id,
    Guid FamilyId,
    string Token,
    DateTimeOffset ExpiresAt);

public sealed record RefreshRotateResult(
    bool Succeeded,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    Principal? Principal = null,
    UserProfile? UserProfile = null,
    IssuedRefreshToken? NextRefreshToken = null);

public sealed record ActiveSessionDto(
    Guid FamilyId,
    DateTimeOffset IssuedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset ExpiresAt,
    string? UserAgent,
    string? IpAddress);

public sealed class RefreshTokenService(
    IssuesDbContext db,
    IOptions<AuthOptions> options,
    TimeProvider timeProvider)
{
    public async Task<IssuedRefreshToken> IssueFamilyAsync(
        Guid principalId,
        string? userAgent,
        string? ipAddress,
        CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        var rtOpts = options.Value.RefreshToken;
        var slidingDays = Math.Clamp(rtOpts.SlidingDays, 1, 365);
        var maxDays = Math.Clamp(rtOpts.AbsoluteMaxDays, slidingDays, 3650);

        var rawToken = GenerateOpaqueToken();
        var familyId = Guid.CreateVersion7();
        var entity = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            PrincipalId = principalId,
            FamilyId = familyId,
            TokenHash = HashOpaqueToken(rawToken),
            IssuedAt = now,
            FamilyCreatedAt = now,
            ExpiresAt = now.AddDays(Math.Min(slidingDays, maxDays)),
            LastUsedAt = now,
            UserAgent = Truncate(userAgent, 512),
            IpAddress = Truncate(ipAddress, 64)
        };

        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);

        return new IssuedRefreshToken(entity.Id, entity.FamilyId, rawToken, entity.ExpiresAt);
    }

    public async Task<RefreshRotateResult> RotateAsync(
        string? rawRefreshToken,
        string? userAgent,
        string? ipAddress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken))
        {
            return new RefreshRotateResult(false, "refresh_token_missing", "缺少 Refresh Token。");
        }

        var now = timeProvider.GetUtcNow();
        var rtOpts = options.Value.RefreshToken;
        var slidingDays = Math.Clamp(rtOpts.SlidingDays, 1, 365);
        var maxDays = Math.Clamp(rtOpts.AbsoluteMaxDays, slidingDays, 3650);
        var hash = HashOpaqueToken(rawRefreshToken);

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // 事务内行级锁确保并发刷新严格串行：一个成功，其余命中 ConsumedAt 触发整族吊销
        var token = await db.RefreshTokens
            .FromSqlInterpolated($"SELECT * FROM issues.refresh_tokens WHERE token_hash = {hash} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (token is null)
        {
            return new RefreshRotateResult(false, "refresh_token_invalid", "Refresh Token 无效。");
        }

        if (token.ConsumedAt.HasValue)
        {
            await RevokeFamilyInternalAsync(token.FamilyId, now, "reuse_detected", ct);
            await tx.CommitAsync(ct);
            return new RefreshRotateResult(false, "refresh_token_reused", "检测到 Refresh Token 重复使用，当前会话族已吊销。");
        }

        if (token.RevokedAt.HasValue)
        {
            return new RefreshRotateResult(false, "refresh_token_revoked", "会话已吊销，请重新登录。");
        }

        var absoluteLimit = token.FamilyCreatedAt.AddDays(maxDays);
        if (now >= token.ExpiresAt || now >= absoluteLimit)
        {
            token.RevokedAt = now;
            token.RevokeReason = "expired";
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new RefreshRotateResult(false, "refresh_token_expired", "登录状态已过期，请重新登录。");
        }

        var principal = await db.Principals
            .Include(p => p.UserProfile)
            .FirstOrDefaultAsync(p => p.Id == token.PrincipalId, ct);

        if (principal?.UserProfile is null || principal.UserProfile.IsDisabled)
        {
            await RevokeFamilyInternalAsync(token.FamilyId, now, "user_disabled", ct);
            await tx.CommitAsync(ct);
            return new RefreshRotateResult(false, "user_disabled", "账号已停用或不存在。");
        }

        var nextRaw = GenerateOpaqueToken();
        var nextExpires = now.AddDays(slidingDays);
        if (nextExpires > absoluteLimit)
        {
            nextExpires = absoluteLimit;
        }

        var nextEntity = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            PrincipalId = token.PrincipalId,
            FamilyId = token.FamilyId,
            TokenHash = HashOpaqueToken(nextRaw),
            IssuedAt = now,
            FamilyCreatedAt = token.FamilyCreatedAt,
            ExpiresAt = nextExpires,
            LastUsedAt = now,
            UserAgent = Truncate(userAgent, 512) ?? token.UserAgent,
            IpAddress = Truncate(ipAddress, 64) ?? token.IpAddress
        };

        token.ConsumedAt = now;
        token.LastUsedAt = now;
        token.ReplacedByTokenId = nextEntity.Id;

        db.RefreshTokens.Add(nextEntity);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new RefreshRotateResult(
            true,
            Principal: principal,
            UserProfile: principal.UserProfile,
            NextRefreshToken: new IssuedRefreshToken(nextEntity.Id, nextEntity.FamilyId, nextRaw, nextEntity.ExpiresAt));
    }

    public async Task RevokeFamilyByTokenAsync(string? rawRefreshToken, string reason = "logout", CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken))
        {
            return;
        }

        var hash = HashOpaqueToken(rawRefreshToken);
        var familyId = await db.RefreshTokens
            .AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => (Guid?)t.FamilyId)
            .FirstOrDefaultAsync(ct);

        if (familyId.HasValue)
        {
            await RevokeFamilyInternalAsync(familyId.Value, timeProvider.GetUtcNow(), reason, ct);
        }
    }

    public async Task<bool> RevokeFamilyByIdAsync(Guid principalId, Guid familyId, string reason = "session_revoked", CancellationToken ct = default)
    {
        var owned = await db.RefreshTokens
            .AsNoTracking()
            .AnyAsync(t => t.PrincipalId == principalId && t.FamilyId == familyId, ct);

        if (!owned)
        {
            return false;
        }

        await RevokeFamilyInternalAsync(familyId, timeProvider.GetUtcNow(), reason, ct);
        return true;
    }

    public async Task RevokeAllForPrincipalAsync(
        Guid principalId,
        string reason,
        CancellationToken ct = default,
        Guid? exceptFamilyId = null)
    {
        var now = timeProvider.GetUtcNow();
        var query = db.RefreshTokens
            .Where(t => t.PrincipalId == principalId && t.RevokedAt == null);

        if (exceptFamilyId.HasValue)
        {
            query = query.Where(t => t.FamilyId != exceptFamilyId.Value);
        }

        var active = await query.ToListAsync(ct);

        if (active.Count == 0)
        {
            return;
        }

        foreach (var t in active)
        {
            t.RevokedAt = now;
            t.RevokeReason = reason;
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ActiveSessionDto>> ListActiveSessionsAsync(Guid principalId, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow();
        var tokens = await db.RefreshTokens
            .AsNoTracking()
            .Where(t => t.PrincipalId == principalId && t.RevokedAt == null && t.ConsumedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.LastUsedAt ?? t.IssuedAt)
            .Select(t => new ActiveSessionDto(
                t.FamilyId,
                t.FamilyCreatedAt,
                t.LastUsedAt ?? t.IssuedAt,
                t.ExpiresAt,
                t.UserAgent,
                t.IpAddress))
            .ToListAsync(ct);

        return tokens;
    }

    private async Task RevokeFamilyInternalAsync(Guid familyId, DateTimeOffset now, string reason, CancellationToken ct)
    {
        var active = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ToListAsync(ct);

        if (active.Count == 0)
        {
            return;
        }

        foreach (var t in active)
        {
            t.RevokedAt = now;
            t.RevokeReason = reason;
        }

        await db.SaveChangesAsync(ct);
    }

    public static string GenerateOpaqueToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(48);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    public static string HashOpaqueToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexStringLower(bytes);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
