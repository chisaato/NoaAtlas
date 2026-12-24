using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public interface IOidcBackchannelHandler
{
    HttpMessageHandler CreateHandler();
}

public sealed record OidcUserClaims(
    string Issuer,
    string Subject,
    string? Email,
    string? DisplayName,
    string? AvatarUrl,
    string[] Groups);

public sealed record OidcPkcePair(
    string CodeVerifier,
    string CodeChallenge);

public sealed class OidcClientService(
    IHttpClientFactory httpClientFactory,
    IMemoryCache memoryCache,
    IOptions<AuthOptions> authOptions,
    TimeProvider timeProvider,
    IOidcBackchannelHandler? backchannelHandler = null)
{
    public const string HttpClientName = "NoaOidc";
    private readonly JsonWebTokenHandler _jwtHandler = new();

    private HttpClient CreateHttpClient()
    {
        if (backchannelHandler is not null)
        {
            return new HttpClient(backchannelHandler.CreateHandler(), disposeHandler: true);
        }

        return httpClientFactory.CreateClient(HttpClientName);
    }

    public OidcProviderConfig? FindEnabledProvider(string providerKey)
    {
        if (string.IsNullOrWhiteSpace(providerKey))
        {
            return null;
        }

        var normalized = providerKey.Trim().ToLowerInvariant();
        return authOptions.Value.Oidc.Providers.FirstOrDefault(p =>
            p.Enabled &&
            !string.IsNullOrWhiteSpace(p.Key) &&
            !string.IsNullOrWhiteSpace(p.Authority) &&
            string.Equals(p.Key.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
    }

    public OidcPkcePair GeneratePkce()
    {
        var verifier = RefreshTokenService.GenerateOpaqueToken();
        var challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        var challenge = Convert.ToBase64String(challengeBytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        return new OidcPkcePair(verifier, challenge);
    }

    public bool IsAllowedReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return false;
        }

        if (!Uri.TryCreate(returnUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return false;
        }

        var origin = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        var allowed = GetAllowedOrigins();
        return allowed.Contains(origin, StringComparer.OrdinalIgnoreCase);
    }

    public string BuildCallbackUrl(string providerKey, string fallbackScheme, string fallbackHost)
    {
        var configuredBase = authOptions.Value.PublicApiBaseUrl;
        var baseUrl = !string.IsNullOrWhiteSpace(configuredBase)
            ? configuredBase.Trim().TrimEnd('/')
            : $"{fallbackScheme}://{fallbackHost}".TrimEnd('/');

        return $"{baseUrl}/api/auth/oidc/{Uri.EscapeDataString(providerKey)}/callback";
    }

    public string ResolveDefaultReturnUrl(string path = "/auth/oidc/callback")
    {
        var baseUrl = string.IsNullOrWhiteSpace(authOptions.Value.FrontendBaseUrl)
            ? "http://localhost:17482"
            : authOptions.Value.FrontendBaseUrl.Trim().TrimEnd('/');

        return $"{baseUrl}{path}";
    }

    public async Task<string> BuildAuthorizeUrlAsync(
        OidcProviderConfig provider,
        string callbackUri,
        string state,
        string nonce,
        string codeChallenge,
        CancellationToken ct = default)
    {
        var discovery = await GetDiscoveryAsync(provider.Authority, forceRefresh: false, ct);
        var scopes = provider.Scopes is { Length: > 0 }
            ? string.Join(' ', provider.Scopes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.Ordinal))
            : "openid profile email";

        var query = new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = provider.ClientId,
            ["redirect_uri"] = callbackUri,
            ["scope"] = scopes,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256"
        };

        var qs = string.Join('&', query
            .Where(kv => !string.IsNullOrEmpty(kv.Value))
            .Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value!)}"));

        var separator = discovery.AuthorizationEndpoint.Contains('?') ? '&' : '?';
        return $"{discovery.AuthorizationEndpoint}{separator}{qs}";
    }

    public async Task<OidcUserClaims> ExchangeCodeAndValidateIdTokenAsync(
        OidcProviderConfig provider,
        string code,
        string callbackUri,
        string codeVerifier,
        string expectedNonce,
        CancellationToken ct = default)
    {
        var discovery = await GetDiscoveryAsync(provider.Authority, forceRefresh: false, ct);
        using var client = CreateHttpClient();

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = callbackUri,
            ["client_id"] = provider.ClientId,
            ["code_verifier"] = codeVerifier
        };

        if (!string.IsNullOrWhiteSpace(provider.ClientSecret))
        {
            form["client_secret"] = provider.ClientSecret;
        }

        using var tokenResponse = await client.PostAsync(
            discovery.TokenEndpoint,
            new FormUrlEncodedContent(form),
            ct);

        if (!tokenResponse.IsSuccessStatusCode)
        {
            var errBody = await tokenResponse.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"OIDC token 交换失败 ({(int)tokenResponse.StatusCode}): {errBody}");
        }

        using var doc = await JsonDocument.ParseAsync(await tokenResponse.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("id_token", out var idTokenProp) ||
            string.IsNullOrWhiteSpace(idTokenProp.GetString()))
        {
            throw new InvalidOperationException("OIDC token 响应缺少 id_token。");
        }

        var idToken = idTokenProp.GetString()!;
        var validationResult = await ValidateIdTokenWithJwksAsync(provider, discovery, idToken, ct);

        if (!validationResult.IsValid || validationResult.ClaimsIdentity is null)
        {
            // JWKS 可能发生轮转，未知 kid 时强制刷新一次后重试
            discovery = await GetDiscoveryAsync(provider.Authority, forceRefresh: true, ct);
            validationResult = await ValidateIdTokenWithJwksAsync(provider, discovery, idToken, ct);
        }

        if (!validationResult.IsValid || validationResult.ClaimsIdentity is null)
        {
            throw new InvalidOperationException($"OIDC id_token 校验失败：{validationResult.Exception?.Message ?? "签名或声明无效"}");
        }

        var identity = validationResult.ClaimsIdentity;
        var nonce = identity.FindFirst("nonce")?.Value;
        if (!string.Equals(nonce, expectedNonce, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("OIDC id_token nonce 不匹配。");
        }

        var issuer = identity.FindFirst("iss")?.Value;
        var subject = identity.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(subject))
        {
            throw new InvalidOperationException("OIDC id_token 缺少必要的 iss 或 sub 声明。");
        }

        var email = identity.FindFirst("email")?.Value;
        var displayName = identity.FindFirst("name")?.Value
            ?? identity.FindFirst("preferred_username")?.Value
            ?? email
            ?? subject;
        var avatarUrl = identity.FindFirst("picture")?.Value;

        var groupsClaim = string.IsNullOrWhiteSpace(provider.GroupsClaim) ? "groups" : provider.GroupsClaim.Trim();
        var groups = identity.FindAll(groupsClaim)
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new OidcUserClaims(
            issuer.Trim(),
            subject.Trim(),
            string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant(),
            displayName?.Trim(),
            string.IsNullOrWhiteSpace(avatarUrl) ? null : avatarUrl.Trim(),
            groups);
    }

    private async Task<TokenValidationResult> ValidateIdTokenWithJwksAsync(
        OidcProviderConfig provider,
        OpenIdConnectConfiguration discovery,
        string idToken,
        CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var expectedIssuer = string.IsNullOrWhiteSpace(discovery.Issuer)
            ? provider.Authority.TrimEnd('/')
            : discovery.Issuer;

        var parameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = discovery.SigningKeys,
            ValidateIssuer = true,
            ValidIssuers = [expectedIssuer, expectedIssuer.TrimEnd('/'), $"{expectedIssuer.TrimEnd('/')}/"],
            ValidateAudience = true,
            ValidAudience = provider.ClientId,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            LifetimeValidator = (notBefore, expires, _, tokenParams) =>
            {
                var skew = tokenParams.ClockSkew;
                if (expires is null)
                {
                    return false;
                }

                if (notBefore.HasValue && now + skew < notBefore.Value)
                {
                    return false;
                }

                return now - skew <= expires.Value;
            }
        };

        ct.ThrowIfCancellationRequested();
        return await _jwtHandler.ValidateTokenAsync(idToken, parameters);
    }

    private async Task<OpenIdConnectConfiguration> GetDiscoveryAsync(
        string authority,
        bool forceRefresh,
        CancellationToken ct)
    {
        var normalizedAuthority = authority.Trim().TrimEnd('/');
        var cacheKey = $"oidc-discovery:{normalizedAuthority}";

        if (!forceRefresh && memoryCache.TryGetValue(cacheKey, out OpenIdConnectConfiguration? cached) && cached is not null)
        {
            return cached;
        }

        using var client = CreateHttpClient();
        var discoveryUrl = $"{normalizedAuthority}/.well-known/openid-configuration";
        var configJson = await client.GetStringAsync(discoveryUrl, ct);
        var config = OpenIdConnectConfiguration.Create(configJson);

        if (!string.IsNullOrWhiteSpace(config.JwksUri))
        {
            var jwksJson = await client.GetStringAsync(config.JwksUri, ct);
            var jwks = new JsonWebKeySet(jwksJson);
            config.JsonWebKeySet = jwks;
            foreach (var key in jwks.GetSigningKeys())
            {
                config.SigningKeys.Add(key);
            }
        }

        memoryCache.Set(cacheKey, config, TimeSpan.FromMinutes(15));
        return config;
    }

    private HashSet<string> GetAllowedOrigins()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddOrigin(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            if (Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
            {
                set.Add(uri.GetLeftPart(UriPartial.Authority).TrimEnd('/'));
            }
        }

        AddOrigin(authOptions.Value.FrontendBaseUrl);
        foreach (var o in authOptions.Value.Cors.AllowedOrigins ?? [])
        {
            AddOrigin(o);
        }

        foreach (var o in authOptions.Value.AllowedFrontendOrigins ?? [])
        {
            AddOrigin(o);
        }

        return set;
    }
}
