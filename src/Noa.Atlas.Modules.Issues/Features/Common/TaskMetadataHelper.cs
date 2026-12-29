using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.Tasks;

namespace Noa.Atlas.Modules.Issues.Features.Common;

/// <summary>
/// 任务与活动通用结构化 Metadata（JSONB）读写、校验与合并辅助类：
/// 支持 coAuthor / syncFrom / syncOut / originRepo 等命名空间键值，
/// 并从 metadata.coAuthor 派生向后兼容的 CoAuthorType / CoAuthorName 投影。
/// </summary>
public static class TaskMetadataHelper
{
    public const string EmptyJson = "{}";
    public const string CoAuthorKey = "coAuthor";
    public const int MaxSerializedBytes = 32 * 1024;
    public const int MaxTopLevelKeys = 64;
    public const int MaxKeyLength = 64;
    public const int MaxDepth = 8;

    public static CoAuthorInfo? ExtractCoAuthor(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson) || metadataJson == EmptyJson)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!doc.RootElement.TryGetProperty(CoAuthorKey, out var coAuthorEl) ||
                coAuthorEl.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? rawName = null;
            if (coAuthorEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
            {
                rawName = nameEl.GetString();
            }

            var normalizedName = CoAuthorContextAccessor.NormalizeName(rawName);
            if (normalizedName is null)
            {
                return null;
            }

            string? rawType = null;
            if (coAuthorEl.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String)
            {
                rawType = typeEl.GetString();
            }

            return new CoAuthorInfo(CoAuthorContextAccessor.NormalizeType(rawType), normalizedName);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string EnsureCoAuthor(string? metadataJson, CoAuthorInfo coAuthor)
    {
        if (ExtractCoAuthor(metadataJson) is not null)
        {
            return NormalizeJsonObjectString(metadataJson);
        }

        var root = ParseAsJsonObject(metadataJson);
        root[CoAuthorKey] = new JsonObject
        {
            ["type"] = CoAuthorContextAccessor.NormalizeType(coAuthor.Type),
            ["name"] = CoAuthorContextAccessor.NormalizeName(coAuthor.Name) ?? "AI"
        };
        return root.ToJsonString();
    }

    public static Dictionary<string, JsonElement> ToDictionary(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson) || metadataJson == EmptyJson)
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            }

            var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                result[prop.Name] = prop.Value.Clone();
            }
            return result;
        }
        catch (JsonException)
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// 将请求传入的命名空间键值合并到既有 metadata JSON 中（按顶层键增量合并而非整块覆盖），
    /// 同时保护 coAuthor 等系统归属不被 null 抹除并限制键名、深度与体积。
    /// </summary>
    public static bool TryMergeMetadata(
        string? existingJson,
        IDictionary<string, JsonElement>? incoming,
        out string mergedJson,
        out string? error)
    {
        var root = ParseAsJsonObject(existingJson);
        if (incoming is null || incoming.Count == 0)
        {
            mergedJson = root.ToJsonString();
            error = null;
            return true;
        }

        foreach (var (rawKey, value) in incoming)
        {
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                mergedJson = EmptyJson;
                error = "metadata 键名不能为空。";
                return false;
            }

            var key = rawKey.Trim();
            if (key.Length > MaxKeyLength)
            {
                mergedJson = EmptyJson;
                error = $"metadata 键名 '{key[..16]}...' 长度不能超过 {MaxKeyLength} 个字符。";
                return false;
            }

            if (key.Any(char.IsControl))
            {
                mergedJson = EmptyJson;
                error = "metadata 键名不能包含控制字符。";
                return false;
            }

            if (ExceedsMaxDepth(value, 1))
            {
                mergedJson = EmptyJson;
                error = $"metadata 键 '{key}' 的嵌套深度不能超过 {MaxDepth} 层。";
                return false;
            }

            // 保护系统 coAuthor 归属：禁止通过 null 抹除，且写入时必须为合法 { type, name } 对象
            if (string.Equals(key, CoAuthorKey, StringComparison.OrdinalIgnoreCase))
            {
                if (value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (value.ValueKind != JsonValueKind.Object)
                {
                    mergedJson = EmptyJson;
                    error = "metadata.coAuthor 必须为包含 name 字段的 JSON 对象。";
                    return false;
                }

                string? rawName = value.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                    ? nEl.GetString()
                    : null;
                var normalizedName = CoAuthorContextAccessor.NormalizeName(rawName);
                if (normalizedName is null)
                {
                    mergedJson = EmptyJson;
                    error = "metadata.coAuthor.name 不能为空。";
                    return false;
                }

                string? rawType = value.TryGetProperty("type", out var tEl) && tEl.ValueKind == JsonValueKind.String
                    ? tEl.GetString()
                    : null;

                root[CoAuthorKey] = new JsonObject
                {
                    ["type"] = CoAuthorContextAccessor.NormalizeType(rawType),
                    ["name"] = normalizedName
                };
                continue;
            }

            if (value.ValueKind == JsonValueKind.Null)
            {
                root.Remove(key);
                continue;
            }

            root[key] = JsonNode.Parse(value.GetRawText());
        }

        if (root.Count > MaxTopLevelKeys)
        {
            mergedJson = EmptyJson;
            error = $"metadata 顶层键数量不能超过 {MaxTopLevelKeys} 个。";
            return false;
        }

        var serialized = root.ToJsonString();
        if (Encoding.UTF8.GetByteCount(serialized) > MaxSerializedBytes)
        {
            mergedJson = EmptyJson;
            error = $"metadata 序列化大小不能超过 {MaxSerializedBytes} 字节。";
            return false;
        }

        mergedJson = serialized;
        error = null;
        return true;
    }

    public static TaskActivityResponse ToActivityResponse(
        Guid id,
        Guid actorPrincipalId,
        string actorName,
        PrincipalKind? actorKind,
        string action,
        string? field,
        string? oldValue,
        string? newValue,
        string? detailMd,
        bool isAgentSummary,
        DateTimeOffset createdAt,
        string? metadataJson)
    {
        var coAuthor = ExtractCoAuthor(metadataJson);
        return new TaskActivityResponse(
            id,
            actorPrincipalId,
            actorName,
            actorKind,
            action,
            field,
            oldValue,
            newValue,
            detailMd,
            isAgentSummary,
            createdAt,
            coAuthor?.Type,
            coAuthor?.Name,
            ToDictionary(metadataJson));
    }

    private static string NormalizeJsonObjectString(string? json) => ParseAsJsonObject(json).ToJsonString();

    private static JsonObject ParseAsJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new JsonObject();
        }

        try
        {
            if (JsonNode.Parse(json) is JsonObject obj)
            {
                return obj;
            }
        }
        catch (JsonException)
        {
            // 非法旧数据回退为空对象
        }

        return new JsonObject();
    }

    private static bool ExceedsMaxDepth(JsonElement element, int currentDepth)
    {
        if (currentDepth > MaxDepth)
        {
            return true;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                if (ExceedsMaxDepth(prop.Value, currentDepth + 1))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (ExceedsMaxDepth(item, currentDepth + 1))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
