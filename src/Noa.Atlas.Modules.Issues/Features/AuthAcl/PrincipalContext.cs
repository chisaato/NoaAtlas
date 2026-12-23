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
    string? Username,
    string? Email,
    PrincipalKind Kind,
    bool IsInstanceAdmin,
    bool HasPassword,
    bool IsAuthenticatedViaToken,
    string AuthMethod);

public interface ICurrentPrincipalAccessor
{
    ValueTask<PrincipalContext> GetCurrentAsync(CancellationToken ct = default);
}

public sealed class HttpCurrentPrincipalAccessor(IHttpContextAccessor httpContextAccessor) : ICurrentPrincipalAccessor
{
    public static readonly Guid DefaultOwnerPrincipalId = Guid.Parse("01900000-0000-7000-8000-000000000001");
    public static readonly Guid DefaultAgentPrincipalId = Guid.Parse("01900000-0000-7000-8000-000000000002");
    public static readonly Guid CollaboratorAlicePrincipalId = Guid.Parse("01900000-0000-7000-8000-000000000003");

    public ValueTask<PrincipalContext> GetCurrentAsync(CancellationToken ct = default)
    {
        var ctx = httpContextAccessor.HttpContext;
        if (ctx?.Items.TryGetValue(NoaAuthDefaults.PrincipalContextItemKey, out var value) == true &&
            value is PrincipalContext principalContext)
        {
            return ValueTask.FromResult(principalContext);
        }

        throw new UnauthorizedAccessException("当前请求未经过有效认证。");
    }

    public static string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim()));
        return Convert.ToHexStringLower(bytes);
    }
}
