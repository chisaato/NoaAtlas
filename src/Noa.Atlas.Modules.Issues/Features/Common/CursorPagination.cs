using System.Text;
using System.Text.Json;

namespace Noa.Atlas.Modules.Issues.Features.Common;

public static class CursorPagination
{
    public const int DefaultTaskLimit = 50;
    public const int MaxTaskLimit = 100;
    public const int DefaultActivityLimit = 30;
    public const int MaxActivityLimit = 100;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record TaskCursorPayload(
        string SortBy,
        string SortDir,
        DateTimeOffset? Timestamp,
        long? Number,
        Guid Id,
        int? Priority = null,
        string? DisplayKey = null);

    public sealed record ActivityCursorPayload(
        DateTimeOffset CreatedAt,
        Guid Id);

    public static string Encode<T>(T payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryDecode<T>(string? cursor, out T? payload)
    {
        payload = default;
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return false;
        }

        try
        {
            var normalized = cursor.Trim()
                .Replace('-', '+')
                .Replace('_', '/');
            var pad = normalized.Length % 4;
            if (pad > 0)
            {
                normalized = normalized.PadRight(normalized.Length + (4 - pad), '=');
            }

            var bytes = Convert.FromBase64String(normalized);
            payload = JsonSerializer.Deserialize<T>(bytes, JsonOptions);
            return payload is not null;
        }
        catch
        {
            return false;
        }
    }
}
