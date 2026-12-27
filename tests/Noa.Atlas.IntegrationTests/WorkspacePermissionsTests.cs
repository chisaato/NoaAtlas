using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class WorkspacePermissionsTests
{
    private static async Task<TestSession> CreateUserAndLoginAsync(
        AtlasWebApplicationFactory factory,
        HttpClient adminClient,
        string username,
        string password = "UserPassword!2026")
    {
        var createRes = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username,
            displayName = username,
            email = $"{username}@noa.test",
            password,
            isInstanceAdmin = false
        });
        var body = await createRes.Content.ReadAsStringAsync();
        Assert.True(createRes.StatusCode == HttpStatusCode.Created, $"创建用户失败: {(int)createRes.StatusCode} {body}");

        var anon = factory.CreateApiClient();
        return await AuthTestHelpers.LoginAsync(anon, username, password);
    }

    [Fact]
    public async Task DefaultWorkspace_AutoFallback_AndProtectionGuards_WorkAsExpected()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 1. 默认 Workspace 存在且引导超管为 Owner
        var workspaces = await adminClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        Assert.Equal(JsonValueKind.Array, workspaces.ValueKind);
        var defaultWs = workspaces.EnumerateArray().First(w => w.GetProperty("isDefault").GetBoolean());
        var defaultWsId = defaultWs.GetProperty("id").GetGuid();
        Assert.Equal("Owner", defaultWs.GetProperty("myRole").GetString());

        // 2. 禁止删除默认 Workspace
        var delDefaultRes = await adminClient.DeleteAsync($"/api/workspaces/{defaultWsId}");
        Assert.Equal(HttpStatusCode.BadRequest, delDefaultRes.StatusCode);
        var delDefaultBody = await delDefaultRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("cannot_delete_default_workspace", delDefaultBody.GetProperty("code").GetString());

        // 3. 新用户自动加入默认 Workspace 且拥有默认私有速记本
        var bobSession = await CreateUserAndLoginAsync(factory, adminClient, "bob_default");
        var bobClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(bobClient, bobSession.AccessToken);

        var bobWorkspaces = await bobClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        Assert.Single(bobWorkspaces.EnumerateArray());
        Assert.Equal(defaultWsId, bobWorkspaces[0].GetProperty("id").GetGuid());
        Assert.Equal("Member", bobWorkspaces[0].GetProperty("myRole").GetString());

        // 不带 X-Workspace-Id 自动回退到默认 Workspace，能看到自己的私有速记本
        var bobProjects = await bobClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.Contains(bobProjects.EnumerateArray(), p =>
            p.GetProperty("workspaceId").GetGuid() == defaultWsId &&
            p.GetProperty("isImplicit").GetBoolean() &&
            p.GetProperty("ownerPrincipalId").GetGuid() == bobSession.PrincipalId);

        // 4. 在新建的独立 Workspace 中，验证保护最后一位 Owner 不能降级或移出
        var soloWsRes = await adminClient.PostAsJsonAsync("/api/workspaces", new
        {
            name = "Solo Guard Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, soloWsRes.StatusCode);
        var soloWsId = (await soloWsRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var demoteLastOwner = await adminClient.PutAsJsonAsync(
            $"/api/workspaces/{soloWsId}/members/{adminSession.PrincipalId}",
            new { role = "Admin" });
        Assert.Equal(HttpStatusCode.BadRequest, demoteLastOwner.StatusCode);
        Assert.Equal("last_owner_protected",
            (await demoteLastOwner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var leaveLastOwner = await adminClient.DeleteAsync(
            $"/api/workspaces/{soloWsId}/members/{adminSession.PrincipalId}");
        Assert.Equal(HttpStatusCode.BadRequest, leaveLastOwner.StatusCode);
    }

    [Fact]
    public async Task TwoTierPermissions_EnforcesIsolation_VisibilityMatrix_Inheritance_AndRemovalCleanup()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var ownerSession = await AuthTestHelpers.LoginAsync(anon);
        var ownerClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(ownerClient, ownerSession.AccessToken);

        var wsAdminSession = await CreateUserAndLoginAsync(factory, ownerClient, "ws_admin");
        var wsMemberSession = await CreateUserAndLoginAsync(factory, ownerClient, "ws_member");
        var wsGuestSession = await CreateUserAndLoginAsync(factory, ownerClient, "ws_guest");
        var outsiderSession = await CreateUserAndLoginAsync(factory, ownerClient, "ws_outsider");

        var wsAdminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(wsAdminClient, wsAdminSession.AccessToken);
        var wsMemberClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(wsMemberClient, wsMemberSession.AccessToken);
        var wsGuestClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(wsGuestClient, wsGuestSession.AccessToken);
        var outsiderClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(outsiderClient, outsiderSession.AccessToken);

        // 创建一个独立的隔离工作空间
        var createWsRes = await ownerClient.PostAsJsonAsync("/api/workspaces", new
        {
            name = "Alpha Studio",
            description = "双层权限验证工作空间"
        });
        Assert.Equal(HttpStatusCode.Created, createWsRes.StatusCode);
        var alphaWs = await createWsRes.Content.ReadFromJsonAsync<JsonElement>();
        var alphaWsId = alphaWs.GetProperty("id").GetGuid();

        // Owner 邀请 Admin / Member / Guest（outsider 不加入）
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(
            $"/api/workspaces/{alphaWsId}/members/{wsAdminSession.PrincipalId}", new { role = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(
            $"/api/workspaces/{alphaWsId}/members/{wsMemberSession.PrincipalId}", new { role = "Member" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync(
            $"/api/workspaces/{alphaWsId}/members/{wsGuestSession.PrincipalId}", new { role = "Guest" })).StatusCode);

        // Admin 不能提拔他人为 Admin/Owner，也不能移出 Owner
        Assert.Equal(HttpStatusCode.Forbidden, (await wsAdminClient.PutAsJsonAsync(
            $"/api/workspaces/{alphaWsId}/members/{wsMemberSession.PrincipalId}", new { role = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wsAdminClient.DeleteAsync(
            $"/api/workspaces/{alphaWsId}/members/{ownerSession.PrincipalId}")).StatusCode);

        // 所有客户端绑定 X-Workspace-Id（纯 UUID）
        foreach (var c in new[] { ownerClient, wsAdminClient, wsMemberClient, wsGuestClient, outsiderClient })
        {
            c.DefaultRequestHeaders.Add("X-Workspace-Id", alphaWsId.ToString());
        }

        // 1. 非成员被拒
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsiderClient.GetAsync($"/api/workspaces/{alphaWsId}")).StatusCode);

        // 2. Private 速记本对 Workspace Owner / Admin 绝对隔离
        var memberPrivateRes = await wsMemberClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Member Private Diary",
            visibility = "Private",
            isImplicit = false
        });
        Assert.Equal(HttpStatusCode.Created, memberPrivateRes.StatusCode);
        var memberPrivateId = (await memberPrivateRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var memberPrivateTaskRes = await wsMemberClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = memberPrivateId,
            title = "Secret personal note"
        });
        Assert.Equal(HttpStatusCode.OK, memberPrivateTaskRes.StatusCode);
        var memberPrivateTaskId = (await memberPrivateTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Owner 和 Admin 均看不到该 Private 项目，也无法访问其任务或修改该项目
        var ownerProjects = await ownerClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.DoesNotContain(ownerProjects.EnumerateArray(), p => p.GetProperty("id").GetGuid() == memberPrivateId);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.GetAsync($"/api/tasks/{memberPrivateTaskId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wsAdminClient.GetAsync($"/api/tasks/{memberPrivateTaskId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ownerClient.PatchAsJsonAsync($"/api/projects/{memberPrivateId}", new { name = "Hacked" })).StatusCode);

        // 3. Workspace 可见性矩阵：Owner/Admin=Admin, Member=Member, Guest=无默认权限
        var wsVisibleProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Team Workspace Board",
            keyPrefix = "TWB",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, wsVisibleProjRes.StatusCode);
        var wsVisibleProjId = (await wsVisibleProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Guest 看不到 Workspace 可见项目，也不能建顶层项目，也不能按 ProjectKey 建任务
        var guestProjectsBefore = await wsGuestClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.DoesNotContain(guestProjectsBefore.EnumerateArray(), p => p.GetProperty("id").GetGuid() == wsVisibleProjId);
        Assert.Equal(HttpStatusCode.Forbidden, (await wsGuestClient.PostAsJsonAsync("/api/projects", new { name = "Guest Root" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wsGuestClient.PostAsJsonAsync("/api/tasks", new { projectKey = "TWB", title = "Guest sneaky task" })).StatusCode);

        // Member 可在 Workspace 可见项目建任务，但无 Admin 权限不能 PATCH 项目
        var memberTaskRes = await wsMemberClient.PostAsJsonAsync("/api/tasks", new { projectKey = "TWB", title = "Member task" });
        Assert.Equal(HttpStatusCode.OK, memberTaskRes.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wsMemberClient.PatchAsJsonAsync($"/api/projects/{wsVisibleProjId}", new { name = "Renamed by member" })).StatusCode);

        // Admin 对 Workspace 可见项目默认拥有 Admin 权限，可 PATCH 项目
        Assert.Equal(HttpStatusCode.OK, (await wsAdminClient.PatchAsJsonAsync($"/api/projects/{wsVisibleProjId}", new { description = "Updated by ws admin" })).StatusCode);

        // 禁止将非 Workspace 成员加入项目 ACL
        var aclOutsiderRes = await ownerClient.PutAsJsonAsync($"/api/projects/{wsVisibleProjId}/acl", new
        {
            principalId = outsiderSession.PrincipalId,
            role = "Member"
        });
        Assert.Equal(HttpStatusCode.BadRequest, aclOutsiderRes.StatusCode);
        Assert.Equal("principal_not_in_workspace",
            (await aclOutsiderRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 4. Shared 项目显式 ACL + ltree 祖先继承
        var sharedRootRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Shared Root",
            keyPrefix = "SHR",
            visibility = "Shared"
        });
        Assert.Equal(HttpStatusCode.Created, sharedRootRes.StatusCode);
        var sharedRootId = (await sharedRootRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var sharedChildRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Shared Child",
            parentId = sharedRootId,
            visibility = "Shared"
        });
        Assert.Equal(HttpStatusCode.Created, sharedChildRes.StatusCode);
        var sharedChildId = (await sharedChildRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 授权前 Guest 和 Member 都看不到 Shared 项目
        Assert.DoesNotContain((await wsGuestClient.GetFromJsonAsync<JsonElement>("/api/projects")).EnumerateArray(),
            p => p.GetProperty("id").GetGuid() == sharedChildId);
        Assert.DoesNotContain((await wsMemberClient.GetFromJsonAsync<JsonElement>("/api/projects")).EnumerateArray(),
            p => p.GetProperty("id").GetGuid() == sharedChildId);

        // 仅在父项目授予 Guest Member ACL -> ltree 自动继承到子项目
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/projects/{sharedRootId}/acl", new
        {
            principalId = wsGuestSession.PrincipalId,
            role = "Member"
        })).StatusCode);

        var guestProjectsAfter = await wsGuestClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.Contains(guestProjectsAfter.EnumerateArray(), p => p.GetProperty("id").GetGuid() == sharedRootId);
        Assert.Contains(guestProjectsAfter.EnumerateArray(), p => p.GetProperty("id").GetGuid() == sharedChildId);

        // Guest 可在被授权的父项目下建子项目和任务
        var guestSubTaskRes = await wsGuestClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = sharedChildId,
            title = "Guest inherited task"
        });
        Assert.Equal(HttpStatusCode.OK, guestSubTaskRes.StatusCode);
        var guestSubTaskId = (await guestSubTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 5. 移出 Workspace 后权限立即失效，且非 Owner 项目上的 acl_entries 被级联清理
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteAsync(
            $"/api/workspaces/{alphaWsId}/members/{wsGuestSession.PrincipalId}")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await wsGuestClient.GetAsync("/api/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wsGuestClient.GetAsync($"/api/tasks/{guestSubTaskId}")).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var connStr = scope.ServiceProvider.GetRequiredService<IConfiguration>()
                .GetSection("ConnectionStrings:Default").Value!;
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT COUNT(*)::int
                FROM issues.acl_entries
                WHERE resource_type = 'Project'
                  AND resource_id = @projectId
                  AND principal_id = @principalId
                """;
            cmd.Parameters.AddWithValue("projectId", sharedRootId);
            cmd.Parameters.AddWithValue("principalId", wsGuestSession.PrincipalId);
            var remainingAcls = (int)(await cmd.ExecuteScalarAsync() ?? 0);
            Assert.Equal(0, remainingAcls);
        }
    }

    [Fact]
    public async Task CrossWorkspaceIsolation_DirectTaskLink_PrincipalsAndMcpPermissions()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var ownerSession = await AuthTestHelpers.LoginAsync(anon);
        var ownerClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(ownerClient, ownerSession.AccessToken);

        var peerSession = await CreateUserAndLoginAsync(factory, ownerClient, "ws_peer");
        var peerClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(peerClient, peerSession.AccessToken);

        // 默认 Workspace 下建项目与 Cycle
        var defaultProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Default Proj",
            keyPrefix = "DEF",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, defaultProjRes.StatusCode);
        var defaultProjId = (await defaultProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var defaultTaskRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = defaultProjId,
            title = "Default WS Task"
        });
        Assert.Equal(HttpStatusCode.OK, defaultTaskRes.StatusCode);
        var defaultTaskId = (await defaultTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 创建第二个 Workspace（不加 peer）
        var betaRes = await ownerClient.PostAsJsonAsync("/api/workspaces", new
        {
            name = "Beta Lab"
        });
        Assert.Equal(HttpStatusCode.Created, betaRes.StatusCode);
        var betaWsId = (await betaRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var ownerBetaClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(ownerBetaClient, ownerSession.AccessToken);
        ownerBetaClient.DefaultRequestHeaders.Add("X-Workspace-Id", betaWsId.ToString());

        var betaProjRes = await ownerBetaClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Beta Proj",
            keyPrefix = "BETA",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, betaProjRes.StatusCode);
        var betaProjId = (await betaProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var betaCycleRes = await ownerBetaClient.PostAsJsonAsync("/api/cycles", new { name = "Beta Sprint 1" });
        Assert.Equal(HttpStatusCode.Created, betaCycleRes.StatusCode);
        var betaCycleId = (await betaCycleRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 跨 Workspace 移动、挂载、加 Cycle 均返回 400
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerBetaClient.PatchAsJsonAsync(
            $"/api/tasks/{defaultTaskId}", new { moveToProjectId = betaProjId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerBetaClient.PostAsync(
            $"/api/tasks/{defaultTaskId}/projects/{betaProjId}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerBetaClient.PostAsJsonAsync(
            $"/api/cycles/{betaCycleId}/tasks", new { taskIdOrKey = defaultTaskId.ToString() })).StatusCode);

        // 2. 单任务直链 GET /api/tasks/{idOrKey} 跨 Workspace 不 404（只要用户对该任务所属项目有权）
        var crossDirectTask = await ownerBetaClient.GetAsync($"/api/tasks/{defaultTaskId}");
        Assert.Equal(HttpStatusCode.OK, crossDirectTask.StatusCode);

        // 3. GET /api/principals 按当前 Workspace 成员过滤；创建 Agent 自动加入当前 Workspace
        var betaPrincipalsBefore = await ownerBetaClient.GetFromJsonAsync<JsonElement>("/api/principals");
        Assert.DoesNotContain(betaPrincipalsBefore.EnumerateArray(), p => p.GetProperty("id").GetGuid() == peerSession.PrincipalId);

        var createAgentRes = await ownerBetaClient.PostAsJsonAsync("/api/principals/agents", new
        {
            username = "beta-bot",
            displayName = "Beta Bot"
        });
        Assert.Equal(HttpStatusCode.Created, createAgentRes.StatusCode);
        var agentId = (await createAgentRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var betaPrincipalsAfter = await ownerBetaClient.GetFromJsonAsync<JsonElement>("/api/principals");
        Assert.Contains(betaPrincipalsAfter.EnumerateArray(), p => p.GetProperty("id").GetGuid() == agentId);

        // 4. MCP quick_capture 对无权项目拒绝写入
        var mcpRes = await peerClient.PostAsJsonAsync("/api/mcp", new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "tools/call",
            @params = new
            {
                name = "quick_capture",
                arguments = new
                {
                    title = "Unauthorized capture",
                    projectKey = "BETA"
                }
            }
        });
        Assert.Equal(HttpStatusCode.OK, mcpRes.StatusCode);
        var mcpBody = await mcpRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(mcpBody.GetProperty("result").GetProperty("isError").GetBoolean());

        // 5. 可以删除非默认且非唯一的 Workspace
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteAsync($"/api/workspaces/{betaWsId}")).StatusCode);
    }

    [Fact]
    public async Task Project_Workflow_Inheritance_And_ClearWorkflowId_Work_EndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var ownerClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(ownerClient, adminSession.AccessToken);

        // 1. 创建未指定 workflowId 的顶层正式项目与隐性速记本：应保持 workflowId=null 并解析为默认方案
        var formalRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Default Workflow Formal",
            keyPrefix = "DWF",
            isImplicit = false,
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, formalRes.StatusCode);
        var formal = await formalRes.Content.ReadFromJsonAsync<JsonElement>();
        var formalId = formal.GetProperty("id").GetGuid();
        Assert.Equal(JsonValueKind.Null, formal.GetProperty("workflowId").ValueKind);
        Assert.Equal("simple", formal.GetProperty("effectiveWorkflow").GetProperty("key").GetString());

        var implicitRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Default Workflow Scratch",
            isImplicit = true,
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, implicitRes.StatusCode);
        var implicitProj = await implicitRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, implicitProj.GetProperty("workflowId").ValueKind);
        Assert.Equal("todo", implicitProj.GetProperty("effectiveWorkflow").GetProperty("key").GetString());

        // 2. 获取 engineering 工作流并显式覆写到正式项目
        var workflows = await ownerClient.GetFromJsonAsync<JsonElement>("/api/workflows");
        var engineeringId = workflows.EnumerateArray()
            .First(w => w.GetProperty("key").GetString() == "engineering")
            .GetProperty("id").GetGuid();

        var overrideRes = await ownerClient.PatchAsJsonAsync($"/api/projects/{formalId}", new
        {
            workflowId = engineeringId
        });
        Assert.Equal(HttpStatusCode.OK, overrideRes.StatusCode);
        var overridden = await overrideRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(engineeringId, overridden.GetProperty("workflowId").GetGuid());
        Assert.Equal("engineering", overridden.GetProperty("effectiveWorkflow").GetProperty("key").GetString());

        // 3. 创建子项目（继承父级 engineering），再清除父级覆写确认双方同时回退到默认 simple
        var childRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Inherited Child",
            parentId = formalId,
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, childRes.StatusCode);
        var child = await childRes.Content.ReadFromJsonAsync<JsonElement>();
        var childId = child.GetProperty("id").GetGuid();
        Assert.Equal(JsonValueKind.Null, child.GetProperty("workflowId").ValueKind);
        Assert.Equal("engineering", child.GetProperty("effectiveWorkflow").GetProperty("key").GetString());

        var clearRes = await ownerClient.PatchAsJsonAsync($"/api/projects/{formalId}", new
        {
            clearWorkflowId = true
        });
        Assert.Equal(HttpStatusCode.OK, clearRes.StatusCode);
        var cleared = await clearRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("workflowId").ValueKind);
        Assert.Equal("simple", cleared.GetProperty("effectiveWorkflow").GetProperty("key").GetString());

        var projects = await ownerClient.GetFromJsonAsync<JsonElement>("/api/projects");
        var refreshedChild = projects.EnumerateArray().First(p => p.GetProperty("id").GetGuid() == childId);
        Assert.Equal("simple", refreshedChild.GetProperty("effectiveWorkflow").GetProperty("key").GetString());
    }

    [Fact]
    public async Task DuplicateWorkspaceNamesAllowed_AndNonGuidWorkspaceIdentifiersRejected()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var aliceSession = await CreateUserAndLoginAsync(factory, adminClient, "alice_dup");
        var aliceClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(aliceClient, aliceSession.AccessToken);

        // 1. 不同用户均可创建名为 "Default Workspace" 的工作区
        var adminWs1Res = await adminClient.PostAsJsonAsync("/api/workspaces", new { name = "Default Workspace" });
        Assert.Equal(HttpStatusCode.Created, adminWs1Res.StatusCode);
        var adminWs1 = await adminWs1Res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(adminWs1.TryGetProperty("slug", out _));

        // 2. 同一用户也可创建多个同名工作区
        var adminWs2Res = await adminClient.PostAsJsonAsync("/api/workspaces", new { name = "Default Workspace" });
        Assert.Equal(HttpStatusCode.Created, adminWs2Res.StatusCode);
        var adminWs2 = await adminWs2Res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(adminWs1.GetProperty("id").GetGuid(), adminWs2.GetProperty("id").GetGuid());

        var aliceWsRes = await aliceClient.PostAsJsonAsync("/api/workspaces", new { name = "Default Workspace" });
        Assert.Equal(HttpStatusCode.Created, aliceWsRes.StatusCode);

        // 3. 非 GUID 单资源路由返回 404
        var nonGuidRouteRes = await adminClient.GetAsync("/api/workspaces/not-a-guid");
        Assert.Equal(HttpStatusCode.NotFound, nonGuidRouteRes.StatusCode);

        // 4. 非 GUID X-Workspace-Id / ?workspaceId= 返回 400 invalid_workspace_id
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/projects"))
        {
            req.Headers.Add("X-Workspace-Id", "default");
            var res = await adminClient.SendAsync(req);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("invalid_workspace_id", body.GetProperty("code").GetString());
        }

        var queryRes = await adminClient.GetAsync("/api/projects?workspaceId=default");
        Assert.Equal(HttpStatusCode.BadRequest, queryRes.StatusCode);
        var queryBody = await queryRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_workspace_id", queryBody.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UserLevelDefaultWorkspace_AndOnboardingPolicies_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 1. 核验迁移后的数据库列与部分唯一索引
        using (var scope = factory.Services.CreateScope())
        {
            var connStr = scope.ServiceProvider.GetRequiredService<IConfiguration>()
                .GetSection("ConnectionStrings:Default").Value!;
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();

            await using var colCmd = conn.CreateCommand();
            colCmd.CommandText = """
                SELECT COUNT(*)::int
                FROM information_schema.columns
                WHERE table_schema = 'issues'
                  AND table_name = 'workspaces'
                  AND column_name IN ('slug', 'is_default')
                """;
            Assert.Equal(0, (int)(await colCmd.ExecuteScalarAsync() ?? -1));

            await using var idxCmd = conn.CreateCommand();
            idxCmd.CommandText = """
                SELECT COUNT(*)::int
                FROM pg_indexes
                WHERE schemaname = 'issues'
                  AND tablename = 'workspace_members'
                  AND indexname = 'ix_workspace_members_principal_default'
                """;
            Assert.Equal(1, (int)(await idxCmd.ExecuteScalarAsync() ?? 0));
        }

        // 2. 创建共享空间并验证用户 A / 用户 B 可分别设置不同默认空间
        var initialAdminWs = await adminClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var sharedWsId = initialAdminWs.EnumerateArray().First(w => w.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();

        var secondWsRes = await adminClient.PostAsJsonAsync("/api/workspaces", new { name = "Second Shared" });
        Assert.Equal(HttpStatusCode.Created, secondWsRes.StatusCode);
        var secondWsId = (await secondWsRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var userASession = await CreateUserAndLoginAsync(factory, adminClient, "user_default_a");
        var userBSession = await CreateUserAndLoginAsync(factory, adminClient, "user_default_b");
        var userAClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(userAClient, userASession.AccessToken);
        var userBClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(userBClient, userBSession.AccessToken);

        // 非成员调用 PUT /api/workspaces/{id}/default 返回 403
        Assert.Equal(HttpStatusCode.Forbidden, (await userAClient.PutAsync($"/api/workspaces/{secondWsId}/default", null)).StatusCode);

        // 加入 userA 到 secondWs 并设为 userA 的默认空间，userB 保持 sharedWs 为默认
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PutAsJsonAsync(
            $"/api/workspaces/{secondWsId}/members/{userASession.PrincipalId}", new { role = "Member" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await userAClient.PutAsync($"/api/workspaces/{secondWsId}/default", null)).StatusCode);

        var projInSecond = await userAClient.PostAsJsonAsync("/api/projects", new { name = "UserA Default Proj", visibility = "Workspace" });
        Assert.Equal(HttpStatusCode.Created, projInSecond.StatusCode);
        Assert.Equal(secondWsId, (await projInSecond.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("workspaceId").GetGuid());

        var userBProjects = await userBClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.All(userBProjects.EnumerateArray(), p => Assert.Equal(sharedWsId, p.GetProperty("workspaceId").GetGuid()));

        // 3. 超管传入不存在的 defaultSharedWorkspaceId 返回 400
        var invalidSharedRes = await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            defaultSharedWorkspaceId = Guid.NewGuid()
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidSharedRes.StatusCode);
        Assert.Equal("invalid_default_shared_workspace",
            (await invalidSharedRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 4. 切换为 PersonalWorkspacePerUser 模式后，新用户获得各自名为 Default Workspace 的独立空间且互不可见
        var switchModeRes = await adminClient.PatchAsJsonAsync("/api/admin/settings", new
        {
            workspaceOnboardingMode = "PersonalWorkspacePerUser"
        });
        Assert.Equal(HttpStatusCode.OK, switchModeRes.StatusCode);
        var modeBody = await switchModeRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PersonalWorkspacePerUser", modeBody.GetProperty("workspaceOnboardingMode").GetString());

        var p1Session = await CreateUserAndLoginAsync(factory, adminClient, "tenant_p1");
        var p2Session = await CreateUserAndLoginAsync(factory, adminClient, "tenant_p2");
        var p1Client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(p1Client, p1Session.AccessToken);
        var p2Client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(p2Client, p2Session.AccessToken);

        var p1Workspaces = await p1Client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var p2Workspaces = await p2Client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        Assert.Single(p1Workspaces.EnumerateArray());
        Assert.Single(p2Workspaces.EnumerateArray());

        var p1WsId = p1Workspaces[0].GetProperty("id").GetGuid();
        var p2WsId = p2Workspaces[0].GetProperty("id").GetGuid();
        Assert.NotEqual(p1WsId, p2WsId);
        Assert.Equal("Default Workspace", p1Workspaces[0].GetProperty("name").GetString());
        Assert.Equal("Default Workspace", p2Workspaces[0].GetProperty("name").GetString());
        Assert.Equal("Owner", p1Workspaces[0].GetProperty("myRole").GetString());
        Assert.True(p1Workspaces[0].GetProperty("isDefault").GetBoolean());
        Assert.Equal("Owner", p2Workspaces[0].GetProperty("myRole").GetString());
        Assert.True(p2Workspaces[0].GetProperty("isDefault").GetBoolean());

        // 互相不能访问对方个人工作区
        Assert.Equal(HttpStatusCode.Forbidden, (await p1Client.GetAsync($"/api/workspaces/{p2WsId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await p2Client.GetAsync($"/api/workspaces/{p1WsId}")).StatusCode);
    }
}
