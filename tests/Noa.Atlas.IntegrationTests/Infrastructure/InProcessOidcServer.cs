using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Noa.Atlas.IntegrationTests.Infrastructure;

public sealed record StubOidcIdentity(
    string Subject,
    string? Email = null,
    string? Name = null,
    string? PreferredUsername = null,
    string? Picture = null,
    string[]? Groups = null,
    string? IssuerOverride = null,
    string? NonceOverride = null);

public sealed class StubOidcProviderState
{
    public required string Key { get; init; }
    public required string Authority { get; init; }
    public required string ClientId { get; init; }
    public required string ClientSecret { get; init; }
    public required RSA Rsa { get; init; }
    public required string KeyId { get; init; }
    public ConcurrentDictionary<string, AuthCodeEntry> Codes { get; } = new(StringComparer.Ordinal);
}

public sealed record AuthCodeEntry(
    string CodeChallenge,
    string Nonce,
    string RedirectUri,
    StubOidcIdentity Identity);

public sealed class InProcessOidcServer : IDisposable
{
    private readonly Dictionary<string, StubOidcProviderState> _providers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _now;
    private readonly JsonWebTokenHandler _jwtHandler = new();

    public InProcessOidcServer(Func<DateTimeOffset> now)
    {
        _now = now;
    }

    public StubOidcProviderState AddProvider(
        string key,
        string authority,
        string clientId,
        string clientSecret = "stub-secret")
    {
        var rsa = RSA.Create(2048);
        var state = new StubOidcProviderState
        {
            Key = key,
            Authority = authority.TrimEnd('/'),
            ClientId = clientId,
            ClientSecret = clientSecret,
            Rsa = rsa,
            KeyId = $"kid-{key}-{Guid.CreateVersion7():N}"[..24]
        };
        _providers[key] = state;
        return state;
    }

    public StubOidcProviderState GetProvider(string key) => _providers[key];

    public string IssueAuthorizationCode(string providerKey, string authorizeUrl, StubOidcIdentity identity)
    {
        var provider = _providers[providerKey];
        var uri = new Uri(authorizeUrl);
        var query = QueryHelpers.ParseQuery(uri.Query);

        var codeChallenge = query["code_challenge"].ToString();
        var nonce = query["nonce"].ToString();
        var redirectUri = query["redirect_uri"].ToString();

        var code = $"ac_{Guid.CreateVersion7():N}";
        provider.Codes[code] = new AuthCodeEntry(codeChallenge, nonce, redirectUri, identity);
        return code;
    }

    public HttpMessageHandler CreateHandler() => new StubOidcHttpMessageHandler(this);

    private Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var url = request.RequestUri?.ToString() ?? string.Empty;
        var provider = _providers.Values.FirstOrDefault(p =>
            url.StartsWith(p.Authority + "/", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(url, p.Authority, StringComparison.OrdinalIgnoreCase));

        if (provider is null)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
        {
            var discovery = new
            {
                issuer = provider.Authority,
                authorization_endpoint = $"{provider.Authority}/authorize",
                token_endpoint = $"{provider.Authority}/token",
                jwks_uri = $"{provider.Authority}/jwks"
            };
            return Task.FromResult(JsonOk(discovery));
        }

        if (path.EndsWith("/jwks", StringComparison.Ordinal))
        {
            var pub = provider.Rsa.ExportParameters(false);
            var jwks = new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA",
                        use = "sig",
                        alg = "RS256",
                        kid = provider.KeyId,
                        n = Base64UrlEncoder.Encode(pub.Modulus!),
                        e = Base64UrlEncoder.Encode(pub.Exponent!)
                    }
                }
            };
            return Task.FromResult(JsonOk(jwks));
        }

        if (path.EndsWith("/token", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
        {
            return HandleTokenAsync(provider, request, ct);
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private async Task<HttpResponseMessage> HandleTokenAsync(
        StubOidcProviderState provider,
        HttpRequestMessage request,
        CancellationToken ct)
    {
        var body = await request.Content!.ReadAsStringAsync(ct);
        var form = QueryHelpers.ParseQuery(body);
        var code = form["code"].ToString();
        var verifier = form["code_verifier"].ToString();
        var redirectUri = form["redirect_uri"].ToString();
        var clientId = form["client_id"].ToString();

        if (!provider.Codes.TryRemove(code, out var entry))
        {
            return JsonError(HttpStatusCode.BadRequest, "invalid_grant");
        }

        if (!string.Equals(clientId, provider.ClientId, StringComparison.Ordinal) ||
            !string.Equals(redirectUri, entry.RedirectUri, StringComparison.Ordinal))
        {
            return JsonError(HttpStatusCode.BadRequest, "invalid_client_or_redirect");
        }

        // 校验 PKCE S256
        var expectedChallenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        if (!string.Equals(expectedChallenge, entry.CodeChallenge, StringComparison.Ordinal))
        {
            return JsonError(HttpStatusCode.BadRequest, "invalid_code_verifier");
        }

        var now = _now();
        var id = entry.Identity;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = id.Subject,
            ["nonce"] = id.NonceOverride ?? entry.Nonce,
            ["iat"] = now.ToUnixTimeSeconds()
        };

        if (!string.IsNullOrWhiteSpace(id.Email))
        {
            claims["email"] = id.Email;
        }

        if (!string.IsNullOrWhiteSpace(id.Name))
        {
            claims["name"] = id.Name;
        }

        if (!string.IsNullOrWhiteSpace(id.PreferredUsername))
        {
            claims["preferred_username"] = id.PreferredUsername;
        }

        if (!string.IsNullOrWhiteSpace(id.Picture))
        {
            claims["picture"] = id.Picture;
        }

        if (id.Groups is { Length: > 0 })
        {
            claims["groups"] = id.Groups;
        }

        var signingKey = new RsaSecurityKey(provider.Rsa) { KeyId = provider.KeyId };
        var idToken = _jwtHandler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = id.IssuerOverride ?? provider.Authority,
            Audience = provider.ClientId,
            Claims = claims,
            NotBefore = now.UtcDateTime.AddSeconds(-5),
            IssuedAt = now.UtcDateTime,
            Expires = now.UtcDateTime.AddMinutes(5),
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256)
        });

        return JsonOk(new
        {
            access_token = $"opaque_{Guid.CreateVersion7():N}",
            token_type = "Bearer",
            id_token = idToken
        });
    }

    private static HttpResponseMessage JsonOk(object payload) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(payload)
        };

    private static HttpResponseMessage JsonError(HttpStatusCode status, string error) =>
        new(status)
        {
            Content = JsonContent.Create(new { error })
        };

    public void Dispose()
    {
        foreach (var p in _providers.Values)
        {
            p.Rsa.Dispose();
        }
    }

    private sealed class StubOidcHttpMessageHandler(InProcessOidcServer server) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => server.HandleAsync(request, cancellationToken);
    }
}
