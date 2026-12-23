using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class OidcLoginAndExchangeTests
{
    [Fact]
    public async Task OidcConfig_RejectsDisallowedReturnUrl_StateReplay_NonceMismatch_AndExpiredExchangeCode()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateNoRedirectClient();

        // /api/auth/config 返回多 Provider 列表且不含 secret
        var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
        var providers = cfg.GetProperty("oidcProviders").EnumerateArray().ToList();
        Assert.Equal(2, providers.Count);
        Assert.DoesNotContain("corp-secret", cfg.GetRawText(), StringComparison.Ordinal);

        // 非法 returnUrl 被拒绝防开放重定向
        var badReturn = await client.GetAsync("/api/auth/oidc/corp/login?returnUrl=https://evil.attacker.test/cb");
        Assert.Equal(HttpStatusCode.BadRequest, badReturn.StatusCode);

        // 正常完成一次回调获得 60s 交换码，推进 61s 后失效
        var (expiredLocation, firstState) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("sub-1", "u1@corp.test", "User One"));
        var expiredCode = await AuthTestHelpers.ExtractCallbackCodeAsync(expiredLocation);

        // 重放同一 state 必须被拒
        var replayStateRes = await client.GetAsync(
            $"/api/auth/oidc/corp/callback?code=fake&state={Uri.EscapeDataString(firstState)}");
        Assert.Equal("invalid_state", AuthTestHelpers.ExtractCallbackError(replayStateRes.Headers.Location!.ToString()));

        fixture.TimeProvider.Advance(TimeSpan.FromSeconds(61));
        var expiredExchange = await client.PostAsJsonAsync("/api/auth/oidc/exchange", new { code = expiredCode });
        Assert.Equal(HttpStatusCode.Unauthorized, expiredExchange.StatusCode);

        // 篡改 nonce 必须拒绝
        var (nonceErrLocation, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("sub-2", "u2@corp.test", "User Two", NonceOverride: "tampered-nonce"));
        Assert.Equal("oidc_token_validation_failed", AuthTestHelpers.ExtractCallbackError(nonceErrLocation));

        // 正常交换码仅能使用一次
        var (okLocation, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("sub-3", "u3@corp.test", "User Three"));
        var oneTimeCode = await AuthTestHelpers.ExtractCallbackCodeAsync(okLocation);

        var firstExchange = await client.PostAsJsonAsync("/api/auth/oidc/exchange", new { code = oneTimeCode });
        Assert.Equal(HttpStatusCode.OK, firstExchange.StatusCode);
        var secondExchange = await client.PostAsJsonAsync("/api/auth/oidc/exchange", new { code = oneTimeCode });
        Assert.Equal(HttpStatusCode.Unauthorized, secondExchange.StatusCode);
    }
}
