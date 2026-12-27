using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class CoAuthorAttributionTests
{
    [Fact]
    public async Task CoAuthorHeader_StampsAllTaskActivities_WhileKeepingAuthenticatedUserAsActor()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await (await client.GetAsync("/api/workspaces")).Content.ReadFromJsonAsync<JsonElement>();
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "CoAuthor Project",
            keyPrefix = "COA"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 携带 X-Atlas-Co-Author 创建任务
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
        {
            Content = JsonContent.Create(new { projectId = projId, title = "AI 协同创建的任务", priority = "High" })
        };
        createReq.Headers.Add("X-Atlas-Co-Author", "Antigravity");
        var createRes = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
        var createdTask = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        var taskId = createdTask.GetProperty("id").GetGuid();

        // 2. 携带 X-Atlas-Co-Author 发表评论
        using var commentReq = new HttpRequestMessage(HttpMethod.Post, $"/api/tasks/{taskId}/activities")
        {
            Content = JsonContent.Create(new { contentMd = "由 **Antigravity** 协同完成排查。" })
        };
        commentReq.Headers.Add("X-Atlas-Co-Author", "Antigravity");
        var commentRes = await client.SendAsync(commentReq);
        Assert.Equal(HttpStatusCode.OK, commentRes.StatusCode);
        var commentJson = await commentRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Agent", commentJson.GetProperty("coAuthorType").GetString());
        Assert.Equal("Antigravity", commentJson.GetProperty("coAuthorName").GetString());

        // 3. 不带 Co-Author 请求头更新标题、优先级与正文（应记为纯人类操作并完整记录动态）
        var patchRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            title = "人工修订标题",
            priority = "Urgent",
            descriptionMd = "补充详细描述"
        });
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);

        // 4. 拉取任务详情校验所有动态的 ActorPrincipalId 与 CoAuthor 归属
        var detail = await (await client.GetAsync($"/api/tasks/{taskId}")).Content.ReadFromJsonAsync<JsonElement>();
        var activities = detail.GetProperty("activities").EnumerateArray().ToList();

        var createdAct = activities.Single(a => a.GetProperty("action").GetString() == "CREATED");
        Assert.Equal(adminSession.PrincipalId, createdAct.GetProperty("actorPrincipalId").GetGuid());
        Assert.Equal("Agent", createdAct.GetProperty("coAuthorType").GetString());
        Assert.Equal("Antigravity", createdAct.GetProperty("coAuthorName").GetString());

        var commentAct = activities.Single(a => a.GetProperty("action").GetString() == "COMMENTED");
        Assert.Equal(adminSession.PrincipalId, commentAct.GetProperty("actorPrincipalId").GetGuid());
        Assert.Equal("Antigravity", commentAct.GetProperty("coAuthorName").GetString());

        var titleEditAct = activities.Single(a =>
            a.GetProperty("action").GetString() == "UPDATED" &&
            a.GetProperty("field").GetString() == "title");
        Assert.Equal(adminSession.PrincipalId, titleEditAct.GetProperty("actorPrincipalId").GetGuid());
        Assert.Equal(JsonValueKind.Null, titleEditAct.GetProperty("coAuthorName").ValueKind);

        Assert.Contains(activities, a =>
            a.GetProperty("action").GetString() == "UPDATED" &&
            a.GetProperty("field").GetString() == "priority" &&
            a.GetProperty("newValue").GetString() == "Urgent");
        Assert.Contains(activities, a =>
            a.GetProperty("action").GetString() == "UPDATED" &&
            a.GetProperty("field").GetString() == "description");
    }

    [Fact]
    public async Task AgentPrincipal_WithoutCoAuthorHeader_FallsBackToAgentDisplayName()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var workspaces = await (await adminClient.GetAsync("/api/workspaces")).Content.ReadFromJsonAsync<JsonElement>();
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Agent Fallback Project",
            keyPrefix = "AGF"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 创建一个 Agent 主体账号并签发 PAT（不带 X-Atlas-Co-Author 头）创建任务
        var agentRes = await adminClient.PostAsJsonAsync("/api/principals/agents", new
        {
            username = "buildbot",
            displayName = "BuildBot"
        });
        Assert.Equal(HttpStatusCode.Created, agentRes.StatusCode);
        var agentId = (await agentRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var tokenRes = await adminClient.PostAsJsonAsync("/api/tokens", new
        {
            principalId = agentId,
            name = "buildbot-pat"
        });
        Assert.Equal(HttpStatusCode.Created, tokenRes.StatusCode);
        var plainToken = (await tokenRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plainTextToken").GetString()!;

        // 授予 Agent 主体项目 Member ACL
        var aclRes = await adminClient.PutAsJsonAsync($"/api/projects/{projId}/acl", new
        {
            principalId = agentId,
            role = "Member"
        });
        Assert.True(aclRes.IsSuccessStatusCode, $"grant ACL failed: {aclRes.StatusCode}");

        var agentClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(agentClient, plainToken);
        var createRes = await agentClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "Agent 自动回退测试"
        });
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
        var taskId = (await createRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var detail = await (await adminClient.GetAsync($"/api/tasks/{taskId}")).Content.ReadFromJsonAsync<JsonElement>();
        var createdAct = detail.GetProperty("activities").EnumerateArray()
            .Single(a => a.GetProperty("action").GetString() == "CREATED");
        Assert.Equal(agentId, createdAct.GetProperty("actorPrincipalId").GetGuid());
        Assert.Equal("Agent", createdAct.GetProperty("coAuthorType").GetString());
        Assert.Equal("BuildBot", createdAct.GetProperty("coAuthorName").GetString());
    }

    [Fact]
    public async Task CliAuthApprove_PropagatesOptionalCoAuthorName_ToTokenExchangeResponse()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var authed = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(authed, adminSession.AccessToken);

        const string verifier = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var startRes = await anon.PostAsJsonAsync("/api/auth/cli/authorize", new
        {
            codeChallenge = challenge,
            codeChallengeMethod = "S256",
            state = "state-coauthor-test",
            clientName = "atlas CLI"
        });
        Assert.Equal(HttpStatusCode.Created, startRes.StatusCode);
        var requestId = (await startRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("requestId").GetGuid();

        var approveRes = await authed.PostAsJsonAsync($"/api/auth/cli/authorize/{requestId}/approve", new
        {
            coAuthorName = "Claude Code"
        });
        Assert.Equal(HttpStatusCode.OK, approveRes.StatusCode);
        var code = (await approveRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

        var tokenRes = await anon.PostAsJsonAsync("/api/auth/cli/token", new
        {
            code,
            codeVerifier = verifier
        });
        Assert.Equal(HttpStatusCode.OK, tokenRes.StatusCode);
        var session = await tokenRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Claude Code", session.GetProperty("coAuthorName").GetString());
    }
}
