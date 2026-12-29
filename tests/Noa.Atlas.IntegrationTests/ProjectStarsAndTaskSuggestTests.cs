using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class ProjectStarsAndTaskSuggestTests
{
    [Fact]
    public async Task ProjectStars_AreIdempotent_IsolatedPerPrincipal_AndEnforceAccess()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var admin = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(admin, adminSession.AccessToken);

        var workspaces = await (await admin.GetAsync("/api/workspaces")).Content.ReadFromJsonAsync<JsonElement>();
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        // 创建两个项目：一个共享（后续授权给成员），一个私有
        var sharedRes = await admin.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Star Shared Project",
            keyPrefix = "SSH",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, sharedRes.StatusCode);
        var sharedId = (await sharedRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var privateRes = await admin.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Star Private Project",
            keyPrefix = "SPR",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, privateRes.StatusCode);
        var privateId = (await privateRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 不存在项目返回 404
        var missingRes = await admin.PutAsync($"/api/projects/{Guid.NewGuid()}/star", null);
        Assert.Equal(HttpStatusCode.NotFound, missingRes.StatusCode);

        // 2. 幂等星标 / 取消星标
        var star1 = await admin.PutAsync($"/api/projects/{sharedId}/star", null);
        Assert.Equal(HttpStatusCode.OK, star1.StatusCode);
        var star1Json = await star1.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(star1Json.GetProperty("isStarred").GetBoolean());

        var star2 = await admin.PutAsync($"/api/projects/{sharedId}/star", null);
        Assert.Equal(HttpStatusCode.OK, star2.StatusCode);

        var adminProjects = await (await admin.GetAsync("/api/projects")).Content.ReadFromJsonAsync<JsonElement>();
        var adminShared = adminProjects.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == sharedId);
        var adminPrivate = adminProjects.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == privateId);
        Assert.True(adminShared.GetProperty("isStarred").GetBoolean());
        Assert.False(adminPrivate.GetProperty("isStarred").GetBoolean());

        // 开启邀请码注册策略
        var settingsRes = await admin.PatchAsJsonAsync("/api/admin/settings", new { localRegistrationPolicy = "InviteOnly" });
        Assert.Equal(HttpStatusCode.OK, settingsRes.StatusCode);

        // 3. 不同 Principal 之间星标隔离 + 私有项目 403
        var memberEmail = $"member-{Guid.NewGuid():N}@example.com";
        var memberPassword = "MemberPassword!123";
        var inviteRes = await admin.PostAsJsonAsync("/api/admin/invites", new { note = "star-test", maxUses = 1, expiresInDays = 7 });
        Assert.Equal(HttpStatusCode.Created, inviteRes.StatusCode);
        var inviteCode = (await inviteRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plainTextCode").GetString()!;

        var memberReg = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = $"member_{Guid.NewGuid():N}"[..16],
            email = memberEmail,
            password = memberPassword,
            displayName = "Star Member",
            inviteCode
        });
        Assert.Equal(HttpStatusCode.Created, memberReg.StatusCode);
        var memberSession = await memberReg.Content.ReadFromJsonAsync<JsonElement>();
        var memberPrincipalId = memberSession.GetProperty("user").GetProperty("principalId").GetGuid();
        var memberToken = memberSession.GetProperty("accessToken").GetString()!;

        var addMemberRes = await admin.PutAsJsonAsync($"/api/workspaces/{wsId}/members/{memberPrincipalId}", new
        {
            role = "Member"
        });
        Assert.Equal(HttpStatusCode.OK, addMemberRes.StatusCode);

        var member = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(member, memberToken);
        member.DefaultRequestHeaders.Add("X-Workspace-Id", wsId.ToString());

        var memberProjects = await (await member.GetAsync("/api/projects")).Content.ReadFromJsonAsync<JsonElement>();
        var memberShared = memberProjects.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == sharedId);
        Assert.False(memberShared.GetProperty("isStarred").GetBoolean());

        var forbidStar = await member.PutAsync($"/api/projects/{privateId}/star", null);
        Assert.Equal(HttpStatusCode.Forbidden, forbidStar.StatusCode);

        var forbidUnstar = await member.DeleteAsync($"/api/projects/{privateId}/star");
        Assert.Equal(HttpStatusCode.Forbidden, forbidUnstar.StatusCode);

        // 4. 取消星标幂等
        var unstar1 = await admin.DeleteAsync($"/api/projects/{sharedId}/star");
        Assert.Equal(HttpStatusCode.OK, unstar1.StatusCode);
        Assert.False((await unstar1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isStarred").GetBoolean());

        var unstar2 = await admin.DeleteAsync($"/api/projects/{sharedId}/star");
        Assert.Equal(HttpStatusCode.OK, unstar2.StatusCode);
    }

    [Fact]
    public async Task TaskSuggest_MatchesKeyNumberAliasAndTitle_SkipsBodyComments_AndEnforcesAcl()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var admin = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(admin, adminSession.AccessToken);

        var workspaces = await (await admin.GetAsync("/api/workspaces")).Content.ReadFromJsonAsync<JsonElement>();
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projARes = await admin.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Suggest Project A",
            keyPrefix = "SGA",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, projARes.StatusCode);
        var projAId = (await projARes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var projBRes = await admin.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Suggest Project B",
            keyPrefix = "SGB",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, projBRes.StatusCode);
        var projBId = (await projBRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 在 A 创建任务，仅正文/评论包含独特词 BodyOnlyToken99
        var t1Res = await admin.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projAId,
            title = "编辑器图片预览支持",
            descriptionMd = "正文独有词 BodyOnlyToken99。"
        });
        Assert.Equal(HttpStatusCode.OK, t1Res.StatusCode);
        var t1 = await t1Res.Content.ReadFromJsonAsync<JsonElement>();
        var t1Id = t1.GetProperty("id").GetGuid();
        var t1Number = t1.GetProperty("number").GetInt64();
        var t1Key = t1.GetProperty("displayKey").GetString()!;

        await admin.PostAsJsonAsync($"/api/tasks/{t1Id}/activities", new
        {
            contentMd = "评论独有词 CommentOnlyToken88。"
        });

        // 在私有项目 B 创建任务，然后迁移到 A 以产生历史别名 SGB-1
        var t2Res = await admin.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projBId,
            title = "跨项目别名检索验证"
        });
        Assert.Equal(HttpStatusCode.OK, t2Res.StatusCode);
        var t2 = await t2Res.Content.ReadFromJsonAsync<JsonElement>();
        var t2Id = t2.GetProperty("id").GetGuid();
        var t2OldKey = t2.GetProperty("displayKey").GetString()!;

        var moveRes = await admin.PatchAsJsonAsync($"/api/tasks/{t2Id}", new
        {
            moveToProjectId = projAId
        });
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);

        // 在私有项目 B 保留一个不可见任务
        var secretRes = await admin.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projBId,
            title = "SecretSuggestTask77"
        });
        Assert.Equal(HttpStatusCode.OK, secretRes.StatusCode);

        // 1. 精确 #number 与 number 命中
        var byHash = await (await admin.GetAsync($"/api/tasks/suggest?q={Uri.EscapeDataString($"#{t1Number}")}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(t1Id, byHash[0].GetProperty("id").GetGuid());

        var byNum = await (await admin.GetAsync($"/api/tasks/suggest?q={t1Number}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(t1Id, byNum[0].GetProperty("id").GetGuid());

        // 1b. 数字前缀联想（如 #13 命中 #134）
        if (t1Number >= 10)
        {
            var prefix = t1Number.ToString()[..^1];
            var byNumPrefix = await (await admin.GetAsync($"/api/tasks/suggest?q={Uri.EscapeDataString($"#{prefix}")}")).Content.ReadFromJsonAsync<JsonElement>();
            Assert.Contains(byNumPrefix.EnumerateArray(), x => x.GetProperty("id").GetGuid() == t1Id);
        }

        // 2. 当前短编号与历史别名命中
        var byKey = await (await admin.GetAsync($"/api/tasks/suggest?q={Uri.EscapeDataString(t1Key.ToLowerInvariant())}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(t1Id, byKey[0].GetProperty("id").GetGuid());

        var byAlias = await (await admin.GetAsync($"/api/tasks/suggest?q={Uri.EscapeDataString(t2OldKey)}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Single(byAlias.EnumerateArray());
        Assert.Equal(t2Id, byAlias[0].GetProperty("id").GetGuid());

        // 3. 标题关键词命中
        var byTitle = await (await admin.GetAsync($"/api/tasks/suggest?q={Uri.EscapeDataString("图片预览")}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(byTitle.EnumerateArray(), x => x.GetProperty("id").GetGuid() == t1Id);

        // 4. 不匹配仅存在于正文或评论的关键词
        var byBody = await (await admin.GetAsync("/api/tasks/suggest?q=BodyOnlyToken99")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(byBody.EnumerateArray());

        var byComment = await (await admin.GetAsync("/api/tasks/suggest?q=CommentOnlyToken88")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(byComment.EnumerateArray());

        // 5. 空查询优先同 projectId
        var emptyPreferA = await (await admin.GetAsync($"/api/tasks/suggest?projectId={projAId}&limit=5")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(emptyPreferA.GetArrayLength() >= 2);
        Assert.Equal(projAId, emptyPreferA[0].GetProperty("projectId").GetGuid());

        // 6. 普通成员看不到私有项目 B 的任务
        await admin.PatchAsJsonAsync("/api/admin/settings", new { localRegistrationPolicy = "InviteOnly" });
        var inviteRes = await admin.PostAsJsonAsync("/api/admin/invites", new { note = "suggest-test", maxUses = 1, expiresInDays = 7 });
        Assert.Equal(HttpStatusCode.Created, inviteRes.StatusCode);
        var inviteCode = (await inviteRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plainTextCode").GetString()!;
        var memberReg = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = $"sug_{Guid.NewGuid():N}"[..16],
            email = $"sug-{Guid.NewGuid():N}@example.com",
            password = "MemberPassword!123",
            displayName = "Suggest Member",
            inviteCode
        });
        Assert.Equal(HttpStatusCode.Created, memberReg.StatusCode);
        var memberSession = await memberReg.Content.ReadFromJsonAsync<JsonElement>();
        var memberPrincipalId = memberSession.GetProperty("user").GetProperty("principalId").GetGuid();
        var memberToken = memberSession.GetProperty("accessToken").GetString()!;
        var addMemberRes = await admin.PutAsJsonAsync($"/api/workspaces/{wsId}/members/{memberPrincipalId}", new { role = "Member" });
        Assert.Equal(HttpStatusCode.OK, addMemberRes.StatusCode);

        var member = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(member, memberToken);
        member.DefaultRequestHeaders.Add("X-Workspace-Id", wsId.ToString());
        var memberSecret = await (await member.GetAsync("/api/tasks/suggest?q=SecretSuggestTask77")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(memberSecret.EnumerateArray());
    }
}
