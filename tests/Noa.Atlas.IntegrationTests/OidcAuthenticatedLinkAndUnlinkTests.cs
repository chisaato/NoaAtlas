using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class OidcAuthenticatedLinkAndUnlinkTests
{
    [Fact]
    public async Task AuthenticatedLink_BlocksConflict_AndGuardsUnlinkLastIdentityWithoutPassword()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateNoRedirectClient();

        // 开启 OIDC 建号
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            allowOidcCreateUser = true
        })).StatusCode);

        // 通过 corp 创建无本地密码的用户 carol
        var (createLoc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            anon,
            fixture,
            "corp",
            new StubOidcIdentity("corp-carol", "carol@corp.test", "Carol"));
        var createEx = await (await anon.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(createLoc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        var carolRes = await anon.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket = createEx.GetProperty("ticket").GetString(),
            username = "carol"
        });
        var carol = AuthTestHelpers.ParseSession(await carolRes.Content.ReadAsStringAsync());

        var carolClient = factory.CreateNoRedirectClient();
        AuthTestHelpers.SetBearer(carolClient, carol.AccessToken);

        // 无本地密码且仅剩 1 个外部身份时禁止解绑（409）
        var idPayload = await carolClient.GetFromJsonAsync<JsonElement>("/api/auth/identities");
        Assert.False(idPayload.GetProperty("hasPassword").GetBoolean());
        var corpIdentityId = idPayload.GetProperty("identities")[0].GetProperty("id").GetGuid();
        Assert.False(idPayload.GetProperty("identities")[0].GetProperty("canUnlink").GetBoolean());

        var blockedUnlink = await carolClient.DeleteAsync($"/api/auth/identities/{corpIdentityId}");
        Assert.Equal(HttpStatusCode.Conflict, blockedUnlink.StatusCode);

        // 已登录的超管尝试绑定已经被 carol 占用的 corp-carol，必须被拒绝且不覆盖
        var adminLinkStart = await adminClient.PostAsJsonAsync("/api/auth/oidc/corp/link/start", new
        {
            returnUrl = $"{AtlasWebApplicationFactory.FrontendOrigin}/auth/oidc/callback"
        });
        var adminAuthUrl = (await adminLinkStart.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authorizeUrl").GetString()!;
        var adminState = QueryHelpers.ParseQuery(new Uri(adminAuthUrl).Query)["state"].ToString();
        var conflictCode = fixture.OidcServer.IssueAuthorizationCode("corp", adminAuthUrl,
            new StubOidcIdentity("corp-carol", "carol@corp.test", "Carol"));
        var conflictCb = await anon.GetAsync(
            $"/api/auth/oidc/corp/callback?code={Uri.EscapeDataString(conflictCode)}&state={Uri.EscapeDataString(adminState)}");
        Assert.Equal("identity_already_linked", AuthTestHelpers.ExtractCallbackError(conflictCb.Headers.Location!.ToString()));

        // carol 在已登录态绑定第二个 Provider (github)
        var linkStart = await carolClient.PostAsJsonAsync("/api/auth/oidc/github/link/start", new
        {
            returnUrl = $"{AtlasWebApplicationFactory.FrontendOrigin}/auth/oidc/callback"
        });
        var ghAuthUrl = (await linkStart.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authorizeUrl").GetString()!;
        var ghState = QueryHelpers.ParseQuery(new Uri(ghAuthUrl).Query)["state"].ToString();
        var ghCode = fixture.OidcServer.IssueAuthorizationCode("github", ghAuthUrl,
            new StubOidcIdentity("gh-carol", "carol@github.test", "Carol GH"));
        var ghCb = await anon.GetAsync(
            $"/api/auth/oidc/github/callback?code={Uri.EscapeDataString(ghCode)}&state={Uri.EscapeDataString(ghState)}");
        var linkedExchange = await (await anon.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(ghCb.Headers.Location!.ToString())
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("linked", linkedExchange.GetProperty("outcome").GetString());

        // 有 2 个身份时可解绑其中 1 个；剩 1 个时仍禁止；设置本地密码后可解绑最后一个
        var idList2 = await carolClient.GetFromJsonAsync<JsonElement>("/api/auth/identities");
        Assert.Equal(2, idList2.GetProperty("identities").GetArrayLength());
        Assert.Equal(HttpStatusCode.NoContent, (await carolClient.DeleteAsync($"/api/auth/identities/{corpIdentityId}")).StatusCode);

        var ghIdentityId = (await carolClient.GetFromJsonAsync<JsonElement>("/api/auth/identities"))
            .GetProperty("identities")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await carolClient.DeleteAsync($"/api/auth/identities/{ghIdentityId}")).StatusCode);

        // 设置首个本地密码后解绑成功，并可用本地密码登录
        Assert.Equal(HttpStatusCode.OK, (await carolClient.PostAsJsonAsync("/api/auth/password", new
        {
            newPassword = "CarolLocalPassword!1"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await carolClient.DeleteAsync($"/api/auth/identities/{ghIdentityId}")).StatusCode);

        var carolLocalLogin = await AuthTestHelpers.LoginAsync(anon, "carol", "CarolLocalPassword!1");
        Assert.Equal(carol.PrincipalId, carolLocalLogin.PrincipalId);
    }
}
