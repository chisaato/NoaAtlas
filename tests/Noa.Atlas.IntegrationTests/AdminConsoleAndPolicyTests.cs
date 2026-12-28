using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class AdminConsoleAndPolicyTests
{
    [Fact]
    public async Task BootstrapAdmin_DoesNotOverwriteChangedPassword_AndEnforcesLastAdminGuard()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();

        Guid adminId;
        await using (var factory = fixture.CreateFactory())
        {
            var anon = factory.CreateApiClient();
            var adminSession = await AuthTestHelpers.LoginAsync(anon);
            adminId = adminSession.PrincipalId;

            var adminClient = factory.CreateApiClient();
            AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

            // 不能降级或停用最后一位活跃超管
            var demoteSelf = await adminClient.PatchAsJsonAsync($"/api/admin/users/{adminId}", new { isInstanceAdmin = false });
            Assert.Equal(HttpStatusCode.Conflict, demoteSelf.StatusCode);
            var demoteBody = await demoteSelf.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("last_instance_admin_protected", demoteBody.GetProperty("code").GetString());

            var disableSelf = await adminClient.PatchAsJsonAsync($"/api/admin/users/{adminId}", new { isDisabled = true });
            Assert.Equal(HttpStatusCode.Conflict, disableSelf.StatusCode);

            // 修改密码
            Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync("/api/auth/password", new
            {
                currentPassword = AtlasWebApplicationFactory.AdminPassword,
                newPassword = "RotatedAdminPassword!99"
            })).StatusCode);

            // 验证 GET /api/admin/settings 返回 configuredProviders 且不泄露 ClientSecret
            var settingsText = await adminClient.GetStringAsync("/api/admin/settings");
            Assert.DoesNotContain("corp-secret", settingsText, StringComparison.Ordinal);
            Assert.DoesNotContain("clientSecret", settingsText, StringComparison.OrdinalIgnoreCase);
            var settingsJson = JsonDocument.Parse(settingsText).RootElement;
            Assert.True(settingsJson.TryGetProperty("configuredProviders", out var getProviders));
            Assert.Equal(JsonValueKind.Array, getProviders.ValueKind);
            Assert.True(getProviders.GetArrayLength() > 0);
        }

        // 重启后 BootstrapAdmin 幂等运行，绝不覆盖已修改密码
        await using (var restarted = fixture.CreateFactory())
        {
            var anon = restarted.CreateApiClient();
            var oldPwdRes = await anon.PostAsJsonAsync("/api/auth/login", new
            {
                login = AtlasWebApplicationFactory.AdminUsername,
                password = AtlasWebApplicationFactory.AdminPassword
            });
            Assert.Equal(HttpStatusCode.Unauthorized, oldPwdRes.StatusCode);

            var newSession = await AuthTestHelpers.LoginAsync(anon, AtlasWebApplicationFactory.AdminUsername, "RotatedAdminPassword!99");
            Assert.Equal(adminId, newSession.PrincipalId);
        }
    }

    [Fact]
    public async Task DynamicRegistration_AdminRoleChecks_DisableUserAndDemotionTakeEffectImmediately()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateApiClient();

        // 默认关闭自助注册
        var blockedReg = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "bob",
            displayName = "Bob",
            email = "bob@noa.test",
            password = "BobPassword!123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, blockedReg.StatusCode);

        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 动态开启自助注册后立即可注册，且 PATCH 响应同样返回 configuredProviders 且不泄露 ClientSecret
        var patchSettingsRes = await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            localRegistrationPolicy = "Open"
        });
        Assert.Equal(HttpStatusCode.OK, patchSettingsRes.StatusCode);
        var patchSettingsText = await patchSettingsRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("corp-secret", patchSettingsText, StringComparison.Ordinal);
        Assert.DoesNotContain("clientSecret", patchSettingsText, StringComparison.OrdinalIgnoreCase);
        var patchSettingsJson = JsonDocument.Parse(patchSettingsText).RootElement;
        Assert.True(patchSettingsJson.TryGetProperty("configuredProviders", out var patchProviders));
        Assert.Equal(JsonValueKind.Array, patchProviders.ValueKind);
        Assert.True(patchProviders.GetArrayLength() > 0);

        // 超管创建无本地密码用户（如预置 OIDC 账号）
        var createPasswordlessRes = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username = "oidc_only",
            displayName = "OIDC Only User",
            email = "oidc_only@noa.test",
            password = (string?)null,
            isInstanceAdmin = false
        });
        Assert.Equal(HttpStatusCode.Created, createPasswordlessRes.StatusCode);
        var passwordlessBody = await createPasswordlessRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(passwordlessBody.GetProperty("hasPassword").GetBoolean());

        var regRes = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "bob",
            displayName = "Bob",
            email = "bob@noa.test",
            password = "BobPassword!123"
        });
        Assert.Equal(HttpStatusCode.Created, regRes.StatusCode);
        var bobSession = AuthTestHelpers.ParseSession(await regRes.Content.ReadAsStringAsync());
        Assert.False(bobSession.IsInstanceAdmin);
        Assert.Equal(1, await AuthTestHelpers.CountImplicitProjectsAsync(factory, bobSession.PrincipalId));

        // 普通用户访问超管后台返回 403
        var bobClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(bobClient, bobSession.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await bobClient.GetAsync("/api/admin/settings")).StatusCode);

        // 提权 Bob 为超管后立即可访问；降级后即使旧 JWT 含 is_admin=true 也立即 403
        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PatchAsJsonAsync($"/api/admin/users/{bobSession.PrincipalId}", new { isInstanceAdmin = true })).StatusCode);
        var bobAdminSession = await AuthTestHelpers.LoginAsync(anon, "bob", "BobPassword!123");
        AuthTestHelpers.SetBearer(bobClient, bobAdminSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await bobClient.GetAsync("/api/admin/settings")).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PatchAsJsonAsync($"/api/admin/users/{bobSession.PrincipalId}", new { isInstanceAdmin = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bobClient.GetAsync("/api/admin/settings")).StatusCode);

        // 停用 Bob 后现有 JWT 与 Refresh Token 立即全部失效
        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PatchAsJsonAsync($"/api/admin/users/{bobSession.PrincipalId}", new { isDisabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bobClient.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = bobAdminSession.RefreshToken })).StatusCode);
    }
}
