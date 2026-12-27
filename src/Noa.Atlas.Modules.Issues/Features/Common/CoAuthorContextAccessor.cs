using Microsoft.AspNetCore.Http;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;

namespace Noa.Atlas.Modules.Issues.Features.Common;

public sealed record CoAuthorInfo(string Type, string Name);

/// <summary>
/// 从当前 HTTP 请求解析 AI / 外部协同执行者身份（借鉴 Git Co-Authored-By）：
/// 权限主体仍为当前登录的真实用户，协同者信息独立记录于审计动态中。
/// </summary>
public sealed class CoAuthorContextAccessor(IHttpContextAccessor httpContextAccessor)
{
    public const string CoAuthorHeaderName = "X-Atlas-Co-Author";
    public const string CoAuthorTypeHeaderName = "X-Atlas-Co-Author-Type";
    public const string DefaultAgentType = "Agent";
    public const int MaxNameLength = 64;
    public const int MaxTypeLength = 32;

    public static string? NormalizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength] : trimmed;
    }

    public static string NormalizeType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultAgentType;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > MaxTypeLength ? trimmed[..MaxTypeLength] : trimmed;
    }

    public CoAuthorInfo? GetCurrent()
    {
        var ctx = httpContextAccessor.HttpContext;
        if (ctx is null)
        {
            return null;
        }

        if (ctx.Request.Headers.TryGetValue(CoAuthorHeaderName, out var nameValues))
        {
            var normalizedName = NormalizeName(nameValues.FirstOrDefault());
            if (normalizedName is not null)
            {
                var rawType = ctx.Request.Headers.TryGetValue(CoAuthorTypeHeaderName, out var typeValues)
                    ? typeValues.FirstOrDefault()
                    : null;
                return new CoAuthorInfo(NormalizeType(rawType), normalizedName);
            }
        }

        if (ctx.Items.TryGetValue(NoaAuthDefaults.PrincipalContextItemKey, out var value) &&
            value is PrincipalContext principal &&
            principal.Kind == PrincipalKind.Agent)
        {
            return new CoAuthorInfo(DefaultAgentType, NormalizeName(principal.DisplayName) ?? "AI");
        }

        return null;
    }
}
