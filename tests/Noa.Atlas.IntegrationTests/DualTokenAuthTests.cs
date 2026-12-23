using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class DualTokenAuthTests
{
    [Fact]
    public async Task ProtectedEndpoints_FailClosedWith401_AndRestartPreservesJwtValidity()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();

        string savedAccessToken;
        Guid adminId;

        await using (var factory = fixture.CreateFactory())
        {
            var anon = factory.CreateApiClient();

            // 所有业务接口默认必须 fail-closed 返回 401
            foreach (var path in new[] { "/api/me", "/api/projects", "/api/workflows", "/api/principals" })
            {
                var res = await anon.GetAsync(path);
                Assert.True(res.StatusCode == HttpStatusCode.Unauthorized, $"{path} 预期 401，实际 {(int)res.StatusCode}");
            }

            var mcpRes = await anon.PostAsJsonAsync("/api/mcp", new { jsonrpc = "2.0", method = "tools/list", id = 1 });
            Assert.Equal(HttpStatusCode.Unauthorized, mcpRes.StatusCode);

            // X-Principal-Id 在 DevMock 关闭时必须无效
            var spoof = factory.CreateApiClient();
            spoof.DefaultRequestHeaders.Add("X-Principal-Id", HttpCurrentPrincipalAccessor.DefaultOwnerPrincipalId.ToString());
            Assert.Equal(HttpStatusCode.Unauthorized, (await spoof.GetAsync("/api/me")).StatusCode);

            // 跨域 CORS preflight 放行配置的前端 Origin
            var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/me");
            preflight.Headers.Add("Origin", AtlasWebApplicationFactory.FrontendOrigin);
            preflight.Headers.Add("Access-Control-Request-Method", "GET");
            preflight.Headers.Add("Access-Control-Request-Headers", "Authorization");
            var corsRes = await anon.SendAsync(preflight);
            Assert.Equal(AtlasWebApplicationFactory.FrontendOrigin,
                corsRes.Headers.GetValues("Access-Control-Allow-Origin").Single());

            // 正常登录获得双 Token（且 JWT Header 包含 kid）
            var session = await AuthTestHelpers.LoginAsync(anon);
            savedAccessToken = session.AccessToken;
            adminId = session.PrincipalId;
            var headerJson = System.Text.Encoding.UTF8.GetString(
                Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(savedAccessToken.Split('.')[0]));
            using var headerDoc = JsonDocument.Parse(headerJson);
            Assert.False(string.IsNullOrWhiteSpace(headerDoc.RootElement.GetProperty("kid").GetString()));

            var authed = factory.CreateApiClient();
            AuthTestHelpers.SetBearer(authed, savedAccessToken);
            var meRes = await authed.GetAsync("/api/me");
            Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);

            // 兼容既有 PAT（Authorization: Bearer noa_... 与 X-Api-Key）
            var patBearer = factory.CreateApiClient();
            AuthTestHelpers.SetBearer(patBearer, "noa_dev_agent_token");
            Assert.Equal(HttpStatusCode.OK, (await patBearer.GetAsync("/api/me")).StatusCode);

            var patHeader = factory.CreateApiClient();
            patHeader.DefaultRequestHeaders.Add("X-Api-Key", "noa_dev_agent_token");
            Assert.Equal(HttpStatusCode.OK, (await patHeader.GetAsync("/api/me")).StatusCode);
        }

        // 模拟后端重启（共享同一个 PG18 库与 KeyDirectory，且 SigningKey 仍为空串 ""）
        await using (var restartedFactory = fixture.CreateFactory())
        {
            var client = restartedFactory.CreateApiClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", savedAccessToken);
            client.DefaultRequestHeaders.Add("Origin", AtlasWebApplicationFactory.FrontendOrigin);

            var meRes = await client.GetAsync("/api/me");
            Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);

            var json = await meRes.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(adminId, json.GetProperty("principalId").GetGuid());
        }
    }

    [Fact]
    public async Task DevMock_OnlyWorksInDevelopmentWhenExplicitlyEnabled()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();

        await using (var prodFactory = fixture.CreateFactory(
            environment: "Production",
            extraConfig: new Dictionary<string, string?> { ["Auth:DevMock:Enabled"] = "true" }))
        {
            var client = prodFactory.CreateApiClient();
            client.DefaultRequestHeaders.Add("X-Principal-Id", HttpCurrentPrincipalAccessor.DefaultOwnerPrincipalId.ToString());
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

            var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
            Assert.False(cfg.GetProperty("devMockEnabled").GetBoolean());
        }

        await using (var devFactory = fixture.CreateFactory(
            environment: "Development",
            extraConfig: new Dictionary<string, string?> { ["Auth:DevMock:Enabled"] = "true" }))
        {
            var client = devFactory.CreateApiClient();
            var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
            Assert.True(cfg.GetProperty("devMockEnabled").GetBoolean());

            // 即使开启 DevMock，不带 X-Principal-Id 也绝不兜底默认用户
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);

            client.DefaultRequestHeaders.Add("X-Principal-Id", HttpCurrentPrincipalAccessor.DefaultOwnerPrincipalId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me")).StatusCode);
        }
    }
}
