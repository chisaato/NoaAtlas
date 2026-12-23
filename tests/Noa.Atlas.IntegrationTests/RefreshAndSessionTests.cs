using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class RefreshAndSessionTests
{
    [Fact]
    public async Task RefreshRotation_ConcurrentReuseRevokesEntireFamily_AndExpiryEnforced()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateApiClient();

        var session = await AuthTestHelpers.LoginAsync(anon);

        // 推进 16 分钟，Access Token 必须立即 401
        fixture.TimeProvider.Advance(TimeSpan.FromMinutes(16));
        var authed = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(authed, session.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await authed.GetAsync("/api/me")).StatusCode);

        // 正常刷新成功并恢复访问
        var refreshRes = await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);
        var rotated = AuthTestHelpers.ParseSession(await refreshRes.Content.ReadAsStringAsync());
        Assert.NotEqual(session.RefreshToken, rotated.RefreshToken);

        AuthTestHelpers.SetBearer(authed, rotated.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await authed.GetAsync("/api/me")).StatusCode);

        // 对同一个 Refresh Token 并发刷新 2 次：1 次成功，1 次触发 reuse_detected 吊销整族
        var c1 = factory.CreateApiClient();
        var c2 = factory.CreateApiClient();
        var results = await Task.WhenAll(
            c1.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = rotated.RefreshToken }),
            c2.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = rotated.RefreshToken }));

        var okRes = results.SingleOrDefault(r => r.StatusCode == HttpStatusCode.OK);
        var failRes = results.SingleOrDefault(r => r.StatusCode == HttpStatusCode.Unauthorized);
        Assert.NotNull(okRes);
        Assert.NotNull(failRes);

        var failBody = await failRes!.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("refresh_token_reused", failBody.GetProperty("code").GetString());

        // 整族已被吊销：刚签发的新 refresh token 与原本未过期的 access token 都必须立即 401
        var wonSession = AuthTestHelpers.ParseSession(await okRes!.Content.ReadAsStringAsync());
        var afterReuse = await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = wonSession.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);

        var wonAccessClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(wonAccessClient, wonSession.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wonAccessClient.GetAsync("/api/me")).StatusCode);

        // 绝对上限 90 天校验
        var fresh = await AuthTestHelpers.LoginAsync(anon);
        fixture.TimeProvider.Advance(TimeSpan.FromDays(91));
        var overMax = await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = fresh.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, overMax.StatusCode);
    }

    [Fact]
    public async Task Sessions_LogoutAll_AndPasswordUpdate_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateApiClient();

        var s1 = await AuthTestHelpers.LoginAsync(anon);
        var s2 = await AuthTestHelpers.LoginAsync(anon);

        var authed = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(authed, s1.AccessToken);

        var sessions = await authed.GetFromJsonAsync<JsonElement>("/api/auth/sessions");
        Assert.True(sessions.GetArrayLength() >= 2);

        // 先吊销其中一个会话（若吊销的是当前 s1，则 s1 自身 Access Token 必须立即 401）
        var s1FamilyId = GetFamilyIdFromJwt(s1.AccessToken);
        var s2FamilyId = GetFamilyIdFromJwt(s2.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await authed.DeleteAsync($"/api/auth/sessions/{s2FamilyId}")).StatusCode);

        var s2Client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(s2Client, s2.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s2Client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = s2.RefreshToken })).StatusCode);

        // 当前 s1 仍有效，执行 logout-all 吊销全部会话后 s1 的 Access Token 也立即 401
        Assert.NotEqual(s1FamilyId, s2FamilyId);
        Assert.Equal(HttpStatusCode.NoContent, (await authed.PostAsync("/api/auth/logout-all", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = s1.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await authed.GetAsync("/api/me")).StatusCode);

        // 单会话 logout 后，对应 Access Token 立即 401
        var sLogout = await AuthTestHelpers.LoginAsync(anon);
        var sLogoutClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(sLogoutClient, sLogout.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await sLogoutClient.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await anon.PostAsJsonAsync("/api/auth/logout", new { refreshToken = sLogout.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sLogoutClient.GetAsync("/api/me")).StatusCode);

        // 修改密码：旧密码错误 401，正确修改后吊销其他活跃会话族并保留当前会话，新密码登录成功
        var s3 = await AuthTestHelpers.LoginAsync(anon);
        var s4 = await AuthTestHelpers.LoginAsync(anon);
        AuthTestHelpers.SetBearer(authed, s3.AccessToken);

        var wrongOld = await authed.PostAsJsonAsync("/api/auth/password", new
        {
            currentPassword = "WrongPassword",
            newPassword = "NewStrongPassword!1"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongOld.StatusCode);

        var changeOk = await authed.PostAsJsonAsync("/api/auth/password", new
        {
            currentPassword = AtlasWebApplicationFactory.AdminPassword,
            newPassword = "NewStrongPassword!1"
        });
        Assert.Equal(HttpStatusCode.OK, changeOk.StatusCode);

        // 当前会话 s3 仍有效，其他会话 s4 立即 401
        Assert.Equal(HttpStatusCode.OK, (await authed.GetAsync("/api/me")).StatusCode);
        var s4Client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(s4Client, s4.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s4Client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = s4.RefreshToken })).StatusCode);

        var newLogin = await AuthTestHelpers.LoginAsync(anon, AtlasWebApplicationFactory.AdminUsername, "NewStrongPassword!1");
        Assert.Equal(s3.PrincipalId, newLogin.PrincipalId);
    }

    private static Guid GetFamilyIdFromJwt(string jwt)
    {
        var payloadJson = System.Text.Encoding.UTF8.GetString(
            Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(jwt.Split('.')[1]));
        using var doc = JsonDocument.Parse(payloadJson);
        return Guid.Parse(doc.RootElement.GetProperty("family_id").GetString()!);
    }
}
