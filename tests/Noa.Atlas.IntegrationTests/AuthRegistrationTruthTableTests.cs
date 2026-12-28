using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class AuthRegistrationTruthTableTests
{
    public static IEnumerable<object[]> AllNinePolicyCombinations()
    {
        var policies = new[] { "Disabled", "InviteOnly", "Open" };
        foreach (var local in policies)
        {
            foreach (var oidc in policies)
            {
                yield return [local, oidc];
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllNinePolicyCombinations))]
    public async Task RegistrationAndOidcTruthTable_AllNineCombinations_EnforcedDeterministically(
        string localPolicy,
        string oidcPolicy)
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateNoRedirectClient();

        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 先为 admin 绑定一个 OIDC 身份，验证「已绑定 OIDC 始终可登录」不变量
        var (bindLoc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            anon, fixture, "corp", new StubOidcIdentity("sub-bound-admin", "bound-admin@corp.test", "Bound Admin"));
        var bindEx = await (await anon.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(bindLoc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        var linkRes = await anon.PostAsJsonAsync("/api/auth/oidc/link-existing", new
        {
            ticket = bindEx.GetProperty("ticket").GetString(),
            login = AtlasWebApplicationFactory.AdminUsername,
            password = AtlasWebApplicationFactory.AdminPassword
        });
        Assert.Equal(HttpStatusCode.OK, linkRes.StatusCode);

        // 设置本次组合策略
        var patchRes = await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            localRegistrationPolicy = localPolicy,
            oidcSignupPolicy = oidcPolicy
        });
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);

        var cfg = await anon.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.Equal(localPolicy, cfg.GetProperty("localRegistrationPolicy").GetString());
        Assert.Equal(oidcPolicy, cfg.GetProperty("oidcSignupPolicy").GetString());

        // 不变量：已绑定 OIDC 始终可登录
        var (reLoginLoc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            anon, fixture, "corp", new StubOidcIdentity("sub-bound-admin", "bound-admin@corp.test", "Bound Admin"));
        var reLoginEx = await (await anon.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(reLoginLoc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("session", reLoginEx.GetProperty("outcome").GetString());

        // 1. 验证本地注册通道
        var regNoInvite = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "local_no_inv",
            displayName = "Local No Invite",
            email = "local_no_inv@test.local",
            password = "StrongPassword!123"
        });

        if (localPolicy == "Disabled")
        {
            Assert.Equal(HttpStatusCode.Forbidden, regNoInvite.StatusCode);
            Assert.Equal("registration_disabled", (await regNoInvite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        else if (localPolicy == "InviteOnly")
        {
            Assert.Equal(HttpStatusCode.BadRequest, regNoInvite.StatusCode);
            Assert.Equal("invite_code_required", (await regNoInvite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

            var badInv = await anon.PostAsJsonAsync("/api/auth/register", new
            {
                username = "local_bad_inv",
                password = "StrongPassword!123",
                inviteCode = "inv_not_real_code"
            });
            Assert.Equal(HttpStatusCode.BadRequest, badInv.StatusCode);
            Assert.Equal("invalid_invite_code", (await badInv.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

            var inviteCode = await CreateInviteCodeAsync(adminClient, maxUses: 1);
            var okReg = await anon.PostAsJsonAsync("/api/auth/register", new
            {
                username = "local_with_inv",
                displayName = "Local Invited",
                password = "StrongPassword!123",
                inviteCode
            });
            Assert.Equal(HttpStatusCode.Created, okReg.StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Created, regNoInvite.StatusCode);
            // Open 模式忽略多余或无效邀请码
            var openWithBogusInv = await anon.PostAsJsonAsync("/api/auth/register", new
            {
                username = "local_open_bogus_inv",
                password = "StrongPassword!123",
                inviteCode = "bogus-ignored"
            });
            Assert.Equal(HttpStatusCode.Created, openWithBogusInv.StatusCode);
        }

        // 2. 验证 OIDC 创号通道
        var (oidcLoc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            anon, fixture, "corp", new StubOidcIdentity("sub-new-user", "new-oidc@corp.test", "New OIDC"));
        var oidcEx = await (await anon.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(oidcLoc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("pending_link", oidcEx.GetProperty("outcome").GetString());
        var ticket = oidcEx.GetProperty("ticket").GetString()!;

        if (oidcPolicy == "Disabled")
        {
            Assert.False(oidcEx.GetProperty("canCreateUser").GetBoolean());
            var blocked = await anon.PostAsJsonAsync("/api/auth/oidc/create-user", new
            {
                ticket,
                username = "oidc_blocked"
            });
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
            Assert.Equal("oidc_signup_disabled", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
        else if (oidcPolicy == "InviteOnly")
        {
            Assert.True(oidcEx.GetProperty("canCreateUser").GetBoolean());
            Assert.True(oidcEx.GetProperty("requireInvite").GetBoolean());

            var missingInv = await anon.PostAsJsonAsync("/api/auth/oidc/create-user", new
            {
                ticket,
                username = "oidc_invited"
            });
            Assert.Equal(HttpStatusCode.BadRequest, missingInv.StatusCode);
            Assert.Equal("invite_code_required", (await missingInv.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

            var inviteCode = await CreateInviteCodeAsync(adminClient, maxUses: 1);
            var created = await anon.PostAsJsonAsync("/api/auth/oidc/create-user", new
            {
                ticket,
                username = "oidc_invited",
                inviteCode
            });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        else
        {
            Assert.True(oidcEx.GetProperty("canCreateUser").GetBoolean());
            Assert.False(oidcEx.GetProperty("requireInvite").GetBoolean());

            var created = await anon.PostAsJsonAsync("/api/auth/oidc/create-user", new
            {
                ticket,
                username = "oidc_open"
            });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
    }

    [Fact]
    public async Task PersonalWorkspaces_ProfileUpdate_AndWorkspaceScopedKeys_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateApiClient();

        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            localRegistrationPolicy = "Open"
        })).StatusCode);

        // 注册两个独立用户 Alice 与 Bob
        var aliceReg = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "alice_iso",
            displayName = "Alice",
            email = "alice@iso.test",
            password = "StrongPassword!123"
        });
        Assert.Equal(HttpStatusCode.Created, aliceReg.StatusCode);
        var aliceSession = AuthTestHelpers.ParseSession(await aliceReg.Content.ReadAsStringAsync());

        var bobReg = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "bob_iso",
            displayName = "Bob",
            email = "bob@iso.test",
            password = "StrongPassword!123"
        });
        Assert.Equal(HttpStatusCode.Created, bobReg.StatusCode);
        var bobSession = AuthTestHelpers.ParseSession(await bobReg.Content.ReadAsStringAsync());

        var aliceClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(aliceClient, aliceSession.AccessToken);
        var bobClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(bobClient, bobSession.AccessToken);

        // 1. 各自拥有专属独立个人工作区，互不包含
        var aliceWorkspaces = await aliceClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var bobWorkspaces = await bobClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        Assert.Single(aliceWorkspaces.EnumerateArray());
        Assert.Single(bobWorkspaces.EnumerateArray());
        var aliceWsId = aliceWorkspaces[0].GetProperty("id").GetGuid();
        var bobWsId = bobWorkspaces[0].GetProperty("id").GetGuid();
        Assert.NotEqual(aliceWsId, bobWsId);
        Assert.Equal("Alice 的工作区", aliceWorkspaces[0].GetProperty("name").GetString());
        Assert.Equal("Bob 的工作区", bobWorkspaces[0].GetProperty("name").GetString());

        // 2. PATCH /api/auth/me 修改显示名、用户名、邮箱，及唯一冲突返回 409
        var conflictUser = await aliceClient.PatchAsJsonAsync("/api/auth/me", new { username = "BOB_ISO" });
        Assert.Equal(HttpStatusCode.Conflict, conflictUser.StatusCode);
        Assert.Equal("username_already_exists", (await conflictUser.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var conflictEmail = await aliceClient.PatchAsJsonAsync("/api/auth/me", new { email = "BOB@ISO.TEST" });
        Assert.Equal(HttpStatusCode.Conflict, conflictEmail.StatusCode);
        Assert.Equal("email_already_exists", (await conflictEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var okProfile = await aliceClient.PatchAsJsonAsync("/api/auth/me", new
        {
            displayName = "Alice Prime",
            username = "Alice.Prime",
            email = "Alice.Prime@ISO.TEST"
        });
        Assert.Equal(HttpStatusCode.OK, okProfile.StatusCode);
        var updatedProfile = await okProfile.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Alice Prime", updatedProfile.GetProperty("displayName").GetString());
        Assert.Equal("alice.prime", updatedProfile.GetProperty("username").GetString());
        Assert.Equal("alice.prime@iso.test", updatedProfile.GetProperty("email").GetString());

        var clearEmailRes = await aliceClient.PatchAsJsonAsync("/api/auth/me", new { clearEmail = true });
        Assert.Equal(HttpStatusCode.OK, clearEmailRes.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await clearEmailRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("email").ValueKind);

        // 3. 不同工作区可以使用相同的 Project.KeyPrefix ("DEV") 与 TaskItem.ShortKey ("DEV-1")，且按当前工作区准确解析
        var aliceProjRes = await aliceClient.PostAsJsonAsync("/api/projects", new { name = "Alice Dev", keyPrefix = "DEV" });
        Assert.Equal(HttpStatusCode.Created, aliceProjRes.StatusCode);
        var aliceProjId = (await aliceProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var bobProjRes = await bobClient.PostAsJsonAsync("/api/projects", new { name = "Bob Dev", keyPrefix = "DEV" });
        Assert.Equal(HttpStatusCode.Created, bobProjRes.StatusCode);
        var bobProjId = (await bobProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var aliceTaskRes = await aliceClient.PostAsJsonAsync("/api/tasks", new { projectId = aliceProjId, title = "Alice DEV-1 Task" });
        Assert.Equal(HttpStatusCode.OK, aliceTaskRes.StatusCode);
        Assert.Equal("DEV-1", (await aliceTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString());

        var bobTaskRes = await bobClient.PostAsJsonAsync("/api/tasks", new { projectId = bobProjId, title = "Bob DEV-1 Task" });
        Assert.Equal(HttpStatusCode.OK, bobTaskRes.StatusCode);
        Assert.Equal("DEV-1", (await bobTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString());

        // 双方按短 ID "DEV-1" 查询均精确命中各自工作区的任务
        var aliceGet = await aliceClient.GetFromJsonAsync<JsonElement>("/api/tasks/DEV-1");
        var bobGet = await bobClient.GetFromJsonAsync<JsonElement>("/api/tasks/DEV-1");
        Assert.Equal("Alice DEV-1 Task", aliceGet.GetProperty("title").GetString());
        Assert.Equal("Bob DEV-1 Task", bobGet.GetProperty("title").GetString());
    }

    private static async Task<string> CreateInviteCodeAsync(HttpClient adminClient, int maxUses)
    {
        var res = await adminClient.PostAsJsonAsync("/api/admin/invites", new
        {
            note = "truth-table-test",
            maxUses,
            expiresInDays = 7
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plainTextCode").GetString()!;
    }
}
