using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class OidcPendingLinkAndCreateTests
{
    [Fact]
    public async Task UnboundOidcWithSameEmail_NeverAutoLogsIn_AndLinkExistingRequiresLivePassword()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateNoRedirectClient();

        // 刻意使用与启动超管完全相同的邮箱 admin@noa.test，验证绝不按邮箱自动绑定
        var (loc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("corp-sub-admin-like", Email: "admin@noa.test", Name: "Same Email User"));
        var code = await AuthTestHelpers.ExtractCallbackCodeAsync(loc);

        var exRes = await client.PostAsJsonAsync("/api/auth/oidc/exchange", new { code });
        Assert.Equal(HttpStatusCode.OK, exRes.StatusCode);
        var exJson = await exRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("pending_link", exJson.GetProperty("outcome").GetString());
        Assert.False(exJson.GetProperty("canCreateUser").GetBoolean());
        var ticket = exJson.GetProperty("ticket").GetString()!;

        // 错密返回 401 且不消耗票据
        var wrongPwd = await client.PostAsJsonAsync("/api/auth/oidc/link-existing", new
        {
            ticket,
            login = AtlasWebApplicationFactory.AdminUsername,
            password = "WrongPassword!"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPwd.StatusCode);

        // 正密绑定成功并返回双 Token
        var linkOk = await client.PostAsJsonAsync("/api/auth/oidc/link-existing", new
        {
            ticket,
            login = AtlasWebApplicationFactory.AdminUsername,
            password = AtlasWebApplicationFactory.AdminPassword
        });
        Assert.Equal(HttpStatusCode.OK, linkOk.StatusCode);
        var linkedSession = AuthTestHelpers.ParseSession(await linkOk.Content.ReadAsStringAsync());
        Assert.True(linkedSession.IsInstanceAdmin);

        // 后续再次使用同一 (iss, sub) 登录直接签发 session
        var (loc2, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("corp-sub-admin-like", Email: "changed-email@corp.test", Name: "Renamed"));
        var code2 = await AuthTestHelpers.ExtractCallbackCodeAsync(loc2);
        var ex2 = await (await client.PostAsJsonAsync("/api/auth/oidc/exchange", new { code = code2 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("session", ex2.GetProperty("outcome").GetString());
        Assert.Equal(linkedSession.PrincipalId, ex2.GetProperty("user").GetProperty("principalId").GetGuid());
    }

    [Fact]
    public async Task CreateUserFromOidc_EnforcesPolicy_Groups_Invite_AndCreatesScratchpadWithoutAdmin()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateNoRedirectClient();

        var adminSession = await AuthTestHelpers.LoginAsync(client);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 配置策略：允许 OIDC 建号，corp 要求组 engineering 且必须携带邀请码
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            allowOidcCreateUser = true,
            providerPolicies = new Dictionary<string, object>
            {
                ["corp"] = new
                {
                    allowCreateUserOverride = (bool?)true,
                    allowedGroups = new[] { "engineering" },
                    requireInvite = true
                }
            }
        })).StatusCode);

        // 1. 不在允许组内的用户被拒
        var (badGroupLoc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("sub-sales", "sales@corp.test", "Sales User", Groups: ["sales"]));
        var badGroupEx = await (await client.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(badGroupLoc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(badGroupEx.GetProperty("canCreateUser").GetBoolean());

        var badGroupCreate = await client.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket = badGroupEx.GetProperty("ticket").GetString(),
            username = "sales1"
        });
        Assert.Equal(HttpStatusCode.Forbidden, badGroupCreate.StatusCode);

        // 2. 合法组内用户：无邀请码被拒；使用一次性邀请码成功创建且自动建速记本、非超管
        var inviteRes = await adminClient.PostAsJsonAsync("/api/admin/invites", new
        {
            note = "工程团队邀请",
            maxUses = 1,
            expiresInDays = 7
        });
        var inviteCode = (await inviteRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plainTextCode").GetString()!;

        var (okLoc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("sub-eng", "eng@corp.test", "Eng User", Groups: ["engineering"]));
        var okEx = await (await client.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(okLoc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(okEx.GetProperty("canCreateUser").GetBoolean());
        Assert.True(okEx.GetProperty("requireInvite").GetBoolean());
        var ticket = okEx.GetProperty("ticket").GetString()!;

        var missingInvite = await client.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket,
            username = "eng1"
        });
        Assert.Equal(HttpStatusCode.Forbidden, missingInvite.StatusCode);

        var createdRes = await client.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket,
            username = "eng1",
            inviteCode
        });
        Assert.Equal(HttpStatusCode.Created, createdRes.StatusCode);
        var engSession = AuthTestHelpers.ParseSession(await createdRes.Content.ReadAsStringAsync());
        Assert.False(engSession.IsInstanceAdmin);
        Assert.False(engSession.HasPassword);
        Assert.Equal(1, await AuthTestHelpers.CountImplicitProjectsAsync(factory, engSession.PrincipalId));

        // 邀请码已被消耗，再次使用必须失败
        var (okLoc2, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("sub-eng-2", "eng2@corp.test", "Eng User 2", Groups: ["engineering"]));
        var okEx2 = await (await client.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(okLoc2)
        })).Content.ReadFromJsonAsync<JsonElement>();
        var reusedInvite = await client.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket = okEx2.GetProperty("ticket").GetString(),
            username = "eng2",
            inviteCode
        });
        Assert.Equal(HttpStatusCode.Forbidden, reusedInvite.StatusCode);
    }

    [Fact]
    public async Task CreateUserFromOidc_EmptyEmail_SavesNullInsteadOfFallingBackToConflictingTicketEmail()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateNoRedirectClient();

        var adminSession = await AuthTestHelpers.LoginAsync(client);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            allowOidcCreateUser = true
        })).StatusCode);

        // 上游声明与超管冲突的邮箱 admin@noa.test
        var (loc, _) = await AuthTestHelpers.RunOidcLoginRoundtripAsync(
            client,
            fixture,
            "corp",
            new StubOidcIdentity("corp-conflict-email", "admin@noa.test", "Conflict Email User"));
        var ex = await (await client.PostAsJsonAsync("/api/auth/oidc/exchange", new
        {
            code = await AuthTestHelpers.ExtractCallbackCodeAsync(loc)
        })).Content.ReadFromJsonAsync<JsonElement>();
        var ticket = ex.GetProperty("ticket").GetString()!;

        // 传入空字符串 email: ""，必须直接保存为 null，不能回退成 ticket.Email 导致 409 冲突
        var createRes = await client.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket,
            username = "noemailuser",
            email = ""
        });
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        var body = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, body.GetProperty("user").GetProperty("email").ValueKind);
    }
}
