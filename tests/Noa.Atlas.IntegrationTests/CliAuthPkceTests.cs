using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class CliAuthPkceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private static (string Verifier, string Challenge) GeneratePkcePair()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var verifier = Base64Url(bytes);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

    [Fact]
    public async Task PkceCallbackFlow_IssuesDualTokens_VisibleInSessions_AndRevocationWorks()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var (verifier, challenge) = GeneratePkcePair();
        const string state = "cli-state-12345";
        const string redirectUri = "http://127.0.0.1:45678/callback";

        // 1. 创建 PKCE 授权请求（匿名）
        var createRes = await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
            state,
            redirectUri,
            clientName = "atlas CLI test"
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<CliAuthController.CliAuthRequestCreatedDto>();
        Assert.NotNull(created);
        Assert.Equal("callback", created.Mode);
        Assert.Equal(redirectUri, created.RedirectUri);

        // 未登录访问详情与批准必须返回 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync($"/api/auth/cli/authorize/{created.RequestId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync($"/api/auth/cli/authorize/{created.RequestId}/approve", null)).StatusCode);

        // 2. 用户登录后查看并确认授权
        var webSession = await AuthTestHelpers.LoginAsync(anon);
        var webClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(webClient, webSession.AccessToken);

        var infoRes = await webClient.GetAsync($"/api/auth/cli/authorize/{created.RequestId}");
        Assert.Equal(HttpStatusCode.OK, infoRes.StatusCode);
        var info = await infoRes.Content.ReadFromJsonAsync<CliAuthController.CliAuthRequestInfoDto>();
        Assert.NotNull(info);
        Assert.Equal("pending", info.Status);
        Assert.Equal("atlas CLI test", info.ClientName);

        var approveRes = await webClient.PostAsync($"/api/auth/cli/authorize/{created.RequestId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approveRes.StatusCode);
        var approved = await approveRes.Content.ReadFromJsonAsync<CliAuthController.CliAuthApproveResponseDto>();
        Assert.NotNull(approved);
        Assert.Equal("callback", approved.Mode);
        Assert.NotNull(approved.CallbackUrl);

        var callbackUri = new Uri(approved.CallbackUrl);
        Assert.Equal("http", callbackUri.Scheme);
        Assert.Equal("127.0.0.1", callbackUri.Host);
        Assert.Equal(45678, callbackUri.Port);
        Assert.Equal("/callback", callbackUri.AbsolutePath);
        var query = HttpUtility.ParseQueryString(callbackUri.Query);
        var code = query["code"];
        Assert.Equal(state, query["state"]);
        Assert.False(string.IsNullOrWhiteSpace(code));

        // 重复批准拒绝
        var reApprove = await webClient.PostAsync($"/api/auth/cli/authorize/{created.RequestId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, reApprove.StatusCode);

        // 3. CLI 用 code + code_verifier 兑换双 Token
        var tokenRes = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code,
            codeVerifier = verifier
        });
        Assert.Equal(HttpStatusCode.OK, tokenRes.StatusCode);
        var cliSession = await tokenRes.Content.ReadFromJsonAsync<AuthSessionController.AuthSessionResponse>(JsonOptions);
        Assert.NotNull(cliSession);
        Assert.False(string.IsNullOrWhiteSpace(cliSession.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(cliSession.RefreshToken));

        // 4. 新签发的 CLI Access Token 可访问受保护接口
        var cliClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(cliClient, cliSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await cliClient.GetAsync("/api/me")).StatusCode);

        // 5. CLI 会话可见于 /api/auth/sessions 且可被吊销
        var sessions = await webClient.GetFromJsonAsync<List<ActiveSessionDto>>("/api/auth/sessions");
        Assert.NotNull(sessions);
        var cliFamily = sessions.FirstOrDefault(s => s.UserAgent == "atlas CLI test");
        Assert.NotNull(cliFamily);

        var revokeRes = await webClient.DeleteAsync($"/api/auth/sessions/{cliFamily.FamilyId}");
        Assert.Equal(HttpStatusCode.NoContent, revokeRes.StatusCode);

        var refreshAfterRevoke = await anon.PostAsJsonAsync("/api/auth/refresh", new
        {
            refreshToken = cliSession.RefreshToken
        });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterRevoke.StatusCode);
    }

    [Fact]
    public async Task PkceTokenExchange_RejectsWrongVerifier_Replay_AndExpiry()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var webSession = await AuthTestHelpers.LoginAsync(anon);
        var webClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(webClient, webSession.AccessToken);

        // Case A: wrong verifier + replay
        var (verifier1, challenge1) = GeneratePkcePair();
        var (wrongVerifier, _) = GeneratePkcePair();
        var create1 = await (await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge1,
            codeChallengeMethod = "S256",
            state = "s1"
        })).Content.ReadFromJsonAsync<CliAuthController.CliAuthRequestCreatedDto>();
        Assert.NotNull(create1);
        Assert.Equal("manual", create1.Mode);

        var approved1 = await (await webClient.PostAsync($"/api/auth/cli/authorize/{create1.RequestId}/approve", null))
            .Content.ReadFromJsonAsync<CliAuthController.CliAuthApproveResponseDto>();
        Assert.NotNull(approved1);
        Assert.Null(approved1.CallbackUrl);

        var wrongRes = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code = approved1.Code,
            codeVerifier = wrongVerifier
        });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongRes.StatusCode);
        var wrongErr = await wrongRes.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("invalid_grant", wrongErr?.Code);

        // 正确 verifier 兑换成功
        var okRes = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code = approved1.Code,
            codeVerifier = verifier1
        });
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);

        // 单次消费：重放必须拒绝
        var replayRes = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code = approved1.Code,
            codeVerifier = verifier1
        });
        Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);

        // Case B: 60s expiry
        var (verifier2, challenge2) = GeneratePkcePair();
        var create2 = await (await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge2,
            codeChallengeMethod = "S256",
            state = "s2"
        })).Content.ReadFromJsonAsync<CliAuthController.CliAuthRequestCreatedDto>();
        Assert.NotNull(create2);
        var approved2 = await (await webClient.PostAsync($"/api/auth/cli/authorize/{create2.RequestId}/approve", null))
            .Content.ReadFromJsonAsync<CliAuthController.CliAuthApproveResponseDto>();
        Assert.NotNull(approved2);

        fixture.TimeProvider.Advance(TimeSpan.FromSeconds(61));
        var expiredRes = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code = approved2.Code,
            codeVerifier = verifier2
        });
        Assert.Equal(HttpStatusCode.Unauthorized, expiredRes.StatusCode);
        var expiredErr = await expiredRes.Content.ReadFromJsonAsync<ApiErrorResponse>();
        Assert.Equal("invalid_grant", expiredErr?.Code);
    }

    [Fact]
    public async Task CreateAndDeny_ValidateConstraintsProperly()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var (_, challenge) = GeneratePkcePair();

        // 拒绝 plain method
        var badMethod = await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge,
            codeChallengeMethod = "plain",
            state = "s"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badMethod.StatusCode);

        // 拒绝非 127.0.0.1 回调
        var badRedirect = await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
            state = "s",
            redirectUri = "https://evil.example/callback"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badRedirect.StatusCode);

        // 正常创建后拒绝
        var createRes = await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
            state = "deny-test"
        });
        var created = await createRes.Content.ReadFromJsonAsync<CliAuthController.CliAuthRequestCreatedDto>();
        Assert.NotNull(created);

        var webSession = await AuthTestHelpers.LoginAsync(anon);
        var webClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(webClient, webSession.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, (await webClient.PostAsync($"/api/auth/cli/authorize/{created.RequestId}/deny", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await webClient.PostAsync($"/api/auth/cli/authorize/{created.RequestId}/approve", null)).StatusCode);
    }

    [Fact]
    public async Task PkceTokenExchange_RejectsNonAsciiCodeVerifier()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var webSession = await AuthTestHelpers.LoginAsync(anon);
        var webClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(webClient, webSession.AccessToken);

        // Encoding.ASCII.GetBytes turns non-ASCII chars into '?', so craft a verifier
        // containing 'é' whose ASCII-replaced string would otherwise match the challenge.
        var asciiEquivalent = new string('?', 43);
        var nonAsciiVerifier = new string('é', 43);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(asciiEquivalent)));

        var create = await (await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
            state = "non-ascii-test"
        })).Content.ReadFromJsonAsync<CliAuthController.CliAuthRequestCreatedDto>();
        Assert.NotNull(create);

        var approved = await (await webClient.PostAsync($"/api/auth/cli/authorize/{create.RequestId}/approve", null))
            .Content.ReadFromJsonAsync<CliAuthController.CliAuthApproveResponseDto>();
        Assert.NotNull(approved);

        var res = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code = approved.Code,
            codeVerifier = nonAsciiVerifier
        });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
