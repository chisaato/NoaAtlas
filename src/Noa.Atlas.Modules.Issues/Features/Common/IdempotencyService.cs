using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Common;

/// <summary>
/// 通用 HTTP 写端点 Idempotency-Key 幂等防重服务：
/// 使用 PostgreSQL 事务级咨询锁（pg_advisory_xact_lock）串行化同键并发请求，避免 TOCTOU 重复写入与 500 冲突，
/// 并在写入新记录时按需批量清理已超过 24 小时 TTL 的历史记录。
/// </summary>
public sealed class IdempotencyService(IssuesDbContext db)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string? NormalizeKey(string? raw, out string? error)
    {
        error = null;
        if (raw is null)
        {
            return null;
        }
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }
        if (trimmed.Length > 128)
        {
            error = "Idempotency-Key 长度不能超过 128 个字符。";
            return null;
        }
        return trimmed;
    }

    public static string ComputeHash(object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        return Convert.ToHexStringLower(bytes);
    }

    public async Task<ActionResult<T>> ExecuteAsync<T>(
        ControllerBase controller,
        Guid workspaceId,
        Guid principalId,
        string routeKey,
        string? rawIdempotencyKey,
        object requestPayload,
        Func<CancellationToken, Task<ActionResult<T>>> action,
        CancellationToken ct)
    {
        var normalizedKey = NormalizeKey(rawIdempotencyKey, out var keyError);
        if (keyError is not null)
        {
            return controller.BadRequest(new ApiErrorResponse("invalid_idempotency_key", keyError));
        }

        if (normalizedKey is null)
        {
            return await action(ct);
        }

        var requestHash = ComputeHash(requestPayload);
        var lockScope = $"idem:{workspaceId:N}:{principalId:N}:{routeKey}:{normalizedKey}";

        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // 事务级咨询锁确保同 key 并发请求串行化，彻底消除 TOCTOU 重复建单与唯一索引 500
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockScope}, 0))",
            ct);

        var now = DateTimeOffset.UtcNow;
        var existing = await db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.WorkspaceId == workspaceId
                     && r.PrincipalId == principalId
                     && r.RouteKey == routeKey
                     && r.IdempotencyKey == normalizedKey,
                ct);

        if (existing is not null)
        {
            if (existing.ExpiresAt > now)
            {
                await tx.CommitAsync(ct);
                if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                {
                    return controller.Conflict(new ApiErrorResponse(
                        "idempotency_key_reused",
                        "同一 Idempotency-Key 不能用于不同的请求内容。"));
                }

                var replayed = JsonSerializer.Deserialize<T>(existing.ResponseBodyJson, JsonOptions);
                return controller.StatusCode(existing.StatusCode, replayed);
            }

            await db.IdempotencyRecords
                .Where(r => r.Id == existing.Id)
                .ExecuteDeleteAsync(ct);
        }

        var result = await action(ct);

        // 仅缓存 2xx 业务成功结果
        if (TryExtractSuccessPayload(result, out var statusCode, out var value))
        {
            var json = JsonSerializer.Serialize(value, JsonOptions);
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                WorkspaceId = workspaceId,
                PrincipalId = principalId,
                RouteKey = routeKey,
                IdempotencyKey = normalizedKey,
                RequestHash = requestHash,
                StatusCode = statusCode,
                ResponseBodyJson = json,
                CreatedAt = now,
                ExpiresAt = now.AddHours(24)
            });
            await db.SaveChangesAsync(ct);

            // 按需顺带批量清理已过期记录（利用 ix_idempotency_records_expires_at 索引）
            await db.IdempotencyRecords
                .Where(r => r.ExpiresAt <= now)
                .ExecuteDeleteAsync(ct);
        }

        await tx.CommitAsync(ct);
        return result;
    }

    private static bool TryExtractSuccessPayload<T>(ActionResult<T> actionResult, out int statusCode, out T? value)
    {
        if (actionResult.Result is ObjectResult obj)
        {
            var code = obj.StatusCode ?? StatusCodes.Status200OK;
            if (code is >= 200 and < 300 && obj.Value is T typed)
            {
                statusCode = code;
                value = typed;
                return true;
            }
        }
        else if (actionResult.Result is null && actionResult.Value is not null)
        {
            statusCode = StatusCodes.Status200OK;
            value = actionResult.Value;
            return true;
        }

        statusCode = 0;
        value = default;
        return false;
    }
}
