using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Npgsql;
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

            // 未开启 DevMock 时不得默认存在 noa_dev_agent_token
            var defaultDevPat = factory.CreateApiClient();
            AuthTestHelpers.SetBearer(defaultDevPat, "noa_dev_agent_token");
            Assert.Equal(HttpStatusCode.Unauthorized, (await defaultDevPat.GetAsync("/api/me")).StatusCode);

            // 显式创建测试 PAT 验证双方式兼容（Authorization: Bearer noa_... 与 X-Api-Key）
            const string testPat = "noa_test_agent_token_value";
            using (var scope = factory.Services.CreateScope())
            {
                var connStr = scope.ServiceProvider.GetRequiredService<IConfiguration>()
                    .GetSection("ConnectionStrings:Default").Value!;
                await using var conn = new NpgsqlConnection(connStr);
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO issues.api_tokens (id, principal_id, name, token_hash, token_prefix, created_at)
                    VALUES (@id, @principalId, @name, @hash, @prefix, @createdAt)
                    """;
                cmd.Parameters.AddWithValue("id", Guid.CreateVersion7());
                cmd.Parameters.AddWithValue("principalId", HttpCurrentPrincipalAccessor.DefaultAgentPrincipalId);
                cmd.Parameters.AddWithValue("name", "Integration Test PAT");
                cmd.Parameters.AddWithValue("hash", HttpCurrentPrincipalAccessor.HashToken(testPat));
                cmd.Parameters.AddWithValue("prefix", "noa_test_age");
                cmd.Parameters.AddWithValue("createdAt", DateTimeOffset.UtcNow);
                await cmd.ExecuteNonQueryAsync();
            }

            var patBearer = factory.CreateApiClient();
            AuthTestHelpers.SetBearer(patBearer, testPat);
            Assert.Equal(HttpStatusCode.OK, (await patBearer.GetAsync("/api/me")).StatusCode);

            var patHeader = factory.CreateApiClient();
            patHeader.DefaultRequestHeaders.Add("X-Api-Key", testPat);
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

            // 非 Development 环境即使开启 DevMock，也不得种子化或放行 noa_dev_agent_token
            using (var scope = prodFactory.Services.CreateScope())
            {
                var connStr = scope.ServiceProvider.GetRequiredService<IConfiguration>()
                    .GetSection("ConnectionStrings:Default").Value!;
                await using var conn = new NpgsqlConnection(connStr);
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*)::int FROM issues.api_tokens WHERE token_hash = @hash";
                cmd.Parameters.AddWithValue("hash", HttpCurrentPrincipalAccessor.HashToken("noa_dev_agent_token"));
                Assert.Equal(0, (int)(await cmd.ExecuteScalarAsync() ?? 0));
            }
            var patClient = prodFactory.CreateApiClient();
            AuthTestHelpers.SetBearer(patClient, "noa_dev_agent_token");
            Assert.Equal(HttpStatusCode.Unauthorized, (await patClient.GetAsync("/api/me")).StatusCode);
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
