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
        Assert.Equal("default", defaultWs.GetProperty("slug").GetString());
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
            name = "Solo Guard Workspace",
            slug = "solo-guard"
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
            slug = "alpha-studio",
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

        // 所有客户端绑定 X-Workspace-Id: alpha-studio（测试 slug 解析）
        foreach (var c in new[] { ownerClient, wsAdminClient, wsMemberClient, wsGuestClient, outsiderClient })
        {
            c.DefaultRequestHeaders.Add("X-Workspace-Id", "alpha-studio");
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
            name = "Beta Lab",
            slug = "beta-lab"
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
}
