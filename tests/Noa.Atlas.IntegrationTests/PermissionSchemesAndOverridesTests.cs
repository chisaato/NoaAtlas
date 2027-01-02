using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class PermissionSchemesAndOverridesTests
{
    private static async Task<(Guid PrincipalId, HttpClient Client, TestSession Session)> CreateUserAsync(
        AtlasWebApplicationFactory factory,
        HttpClient adminClient,
        string username,
        string password = "UserPassword!2026")
    {
        var res = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username,
            displayName = username,
            email = $"{username}@noa.test",
            password,
            isInstanceAdmin = false
        });
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.Created, $"创建用户失败: {(int)res.StatusCode} {body}");
        var created = JsonDocument.Parse(body).RootElement;
        var principalId = created.GetProperty("principalId").GetGuid();

        var anon = factory.CreateApiClient();
        var session = await AuthTestHelpers.LoginAsync(anon, username, password);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, session.AccessToken);
        return (principalId, client, session);
    }

    private static async Task<Guid> GetDefaultWorkspaceIdAsync(HttpClient client)
    {
        var list = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        Assert.True(list.GetArrayLength() > 0, "用户应至少拥有一个默认工作空间。");
        return list[0].GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task PermissionSchemes_Groups_ThreeLayerOverrides_Explain_And_Audit_Work_EndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var (ownerId, ownerClient, _) = await CreateUserAsync(factory, adminClient, "rbac_owner");
        var (devId, devClient, _) = await CreateUserAsync(factory, adminClient, "rbac_dev");
        var (guestId, guestClient, _) = await CreateUserAsync(factory, adminClient, "rbac_guest");

        var wsId = await GetDefaultWorkspaceIdAsync(ownerClient);

        // 1. Catalog 返回 14 个工作空间权限与 16 个项目权限
        var catalog = await ownerClient.GetFromJsonAsync<JsonElement>("/api/permissions/catalog");
        Assert.Equal(14, catalog.GetProperty("workspacePermissions").GetArrayLength());
        Assert.Equal(16, catalog.GetProperty("projectPermissions").GetArrayLength());

        // 2. 将 dev 加入工作空间为 Member，guest 为 Guest
        var addDevRes = await ownerClient.PutAsJsonAsync($"/api/workspaces/{wsId}/members/{devId}", new { role = "Member" });
        Assert.Equal(HttpStatusCode.OK, addDevRes.StatusCode);
        var addGuestRes = await ownerClient.PutAsJsonAsync($"/api/workspaces/{wsId}/members/{guestId}", new { role = "Guest" });
        Assert.Equal(HttpStatusCode.OK, addGuestRes.StatusCode);

        // 3. 系统模板已自动种入；验证包含 standard 与 external-feedback
        var schemes = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/workspaces/{wsId}/permission-schemes");
        Assert.True(schemes.GetArrayLength() >= 2);
        var standardScheme = schemes.EnumerateArray().FirstOrDefault(s => s.GetProperty("key").GetString() == "standard");
        Assert.NotEqual(JsonValueKind.Undefined, standardScheme.ValueKind);
        var externalFeedbackScheme = schemes.EnumerateArray().FirstOrDefault(s => s.GetProperty("key").GetString() == "external-feedback");
        Assert.NotEqual(JsonValueKind.Undefined, externalFeedbackScheme.ValueKind);

        // 4. 创建工作空间用户组 AllowGroup / DenyGroup，并同时把 dev 放入两组验证组层 Deny > Allow
        var createAllowGroup = await ownerClient.PostAsJsonAsync($"/api/workspaces/{wsId}/groups", new
        {
            name = "editors",
            description = "允许编辑任务",
            memberPrincipalIds = new[] { devId }
        });
        Assert.Equal(HttpStatusCode.Created, createAllowGroup.StatusCode);
        var allowGroupId = (await createAllowGroup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var createDenyGroup = await ownerClient.PostAsJsonAsync($"/api/workspaces/{wsId}/groups", new
        {
            name = "frozen",
            description = "冻结编辑",
            memberPrincipalIds = new[] { devId }
        });
        Assert.Equal(HttpStatusCode.Created, createDenyGroup.StatusCode);
        var denyGroupId = (await createDenyGroup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 5. 创建一个自定义权限方案：editors 允许 task.edit / task.comment / task.view，frozen 拒绝 task.edit
        var createSchemeRes = await ownerClient.PostAsJsonAsync($"/api/workspaces/{wsId}/permission-schemes", new
        {
            name = "分组覆盖测试方案",
            description = "验证组层 Deny > Allow 以及个人覆盖 Specific Wins",
            rules = new object[]
            {
                new { permissionKey = "project.view", subjectType = "Group", subjectPrincipalId = allowGroupId, effect = "Allow" },
                new { permissionKey = "task.edit", subjectType = "Group", subjectPrincipalId = allowGroupId, effect = "Allow" },
                new { permissionKey = "task.comment", subjectType = "Group", subjectPrincipalId = allowGroupId, effect = "Allow" },
                new { permissionKey = "task.edit", subjectType = "Group", subjectPrincipalId = denyGroupId, effect = "Deny" },
                new { permissionKey = "project.view", subjectType = "ProjectRole", subjectKey = "Viewer", effect = "Allow" }
            }
        });
        var schemeBody = await createSchemeRes.Content.ReadAsStringAsync();
        Assert.True(createSchemeRes.StatusCode == HttpStatusCode.Created, $"创建方案失败: {(int)createSchemeRes.StatusCode} {schemeBody}");
        var customSchemeId = JsonDocument.Parse(schemeBody).RootElement.GetProperty("id").GetGuid();

        // 6. 创建 Workspace 级项目并绑定自定义方案
        ownerClient.DefaultRequestHeaders.Add("X-Workspace-Id", wsId.ToString());
        devClient.DefaultRequestHeaders.Add("X-Workspace-Id", wsId.ToString());
        guestClient.DefaultRequestHeaders.Add("X-Workspace-Id", wsId.ToString());

        var createProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "RBAC Demo",
            keyPrefix = "RBC",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, createProjRes.StatusCode);
        var projectId = (await createProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var bindRes = await ownerClient.PutAsJsonAsync($"/api/projects/{projectId}/permission-scheme", new
        {
            permissionSchemeId = customSchemeId
        });
        Assert.Equal(HttpStatusCode.OK, bindRes.StatusCode);

        // 在被项目绑定时尝试删除方案必须返回 409
        var deleteBoundRes = await ownerClient.DeleteAsync($"/api/workspaces/{wsId}/permission-schemes/{customSchemeId}");
        Assert.Equal(HttpStatusCode.Conflict, deleteBoundRes.StatusCode);

        // 将工作区用户组加入项目 ACL（无需写入 WorkspaceMembers）并验证 ListAcl 返回 principalType == Group
        var addGroupAclRes = await ownerClient.PutAsJsonAsync($"/api/projects/{projectId}/acl", new
        {
            principalId = allowGroupId,
            role = "Member"
        });
        Assert.Equal(HttpStatusCode.OK, addGroupAclRes.StatusCode);
        var aclItems = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/projects/{projectId}/acl");
        var groupAclItem = aclItems.EnumerateArray().FirstOrDefault(a => a.GetProperty("principalId").GetGuid() == allowGroupId);
        Assert.NotEqual(JsonValueKind.Undefined, groupAclItem.ValueKind);
        Assert.Equal("Group", groupAclItem.GetProperty("principalType").GetString());

        // 创建一条任务供后续动作校验
        var createTaskRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId,
            title = "校验三层覆盖"
        });
        Assert.Equal(HttpStatusCode.OK, createTaskRes.StatusCode);
        var taskId = (await createTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 7. 同层组冲突：dev 同时在 editors(Allow) 和 frozen(Deny) 中 -> task.edit 被拒绝，task.comment 仍允许
        var devEditDenied = await devClient.PatchAsJsonAsync($"/api/tasks/{taskId}", new { title = "应被组拒绝" });
        Assert.Equal(HttpStatusCode.Forbidden, devEditDenied.StatusCode);

        var devCommentAllowed = await devClient.PostAsJsonAsync($"/api/tasks/{taskId}/activities", new { contentMd = "评论允许通过" });
        Assert.Equal(HttpStatusCode.OK, devCommentAllowed.StatusCode);

        // Explain 接口应体现继承拒绝原因
        var explainBefore = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/projects/{projectId}/permissions/explain?principalId={devId}");
        var editItemBefore = explainBefore.GetProperty("items").EnumerateArray().First(i => i.GetProperty("permissionKey").GetString() == "task.edit");
        Assert.False(editItemBefore.GetProperty("allowed").GetBoolean());
        Assert.False(editItemBefore.GetProperty("inheritedAllowed").GetBoolean());
        Assert.Equal("SchemeGroupDeny", editItemBefore.GetProperty("inheritedSource").GetString());

        // 8. 个人 Override（Specific Wins）：给 dev 单独 Allow task.edit、单独 Deny task.comment
        var overrideRes = await ownerClient.PutAsJsonAsync($"/api/projects/{projectId}/permission-overrides/{devId}", new
        {
            items = new object[]
            {
                new { permissionKey = "task.edit", effect = "Allow", reason = "值班临时放行" },
                new { permissionKey = "task.comment", effect = "Deny", reason = "禁言测试" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, overrideRes.StatusCode);

        var devEditAllowed = await devClient.PatchAsJsonAsync($"/api/tasks/{taskId}", new { title = "个人覆盖放行成功" });
        Assert.Equal(HttpStatusCode.OK, devEditAllowed.StatusCode);

        var devCommentDenied = await devClient.PostAsJsonAsync($"/api/tasks/{taskId}/activities", new { contentMd = "应被个人覆盖拒绝" });
        Assert.Equal(HttpStatusCode.Forbidden, devCommentDenied.StatusCode);

        var explainAfter = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/projects/{projectId}/permissions/explain?principalId={devId}");
        var editItemAfter = explainAfter.GetProperty("items").EnumerateArray().First(i => i.GetProperty("permissionKey").GetString() == "task.edit");
        Assert.True(editItemAfter.GetProperty("allowed").GetBoolean());
        Assert.Equal("UserOverrideAllow", editItemAfter.GetProperty("source").GetString());
        Assert.Equal("Allow", editItemAfter.GetProperty("overrideEffect").GetString());
        Assert.False(editItemAfter.GetProperty("inheritedAllowed").GetBoolean());

        // 9. 验证 Project/Task 详情响应返回 myPermissions 能力列表
        var taskDetail = await devClient.GetFromJsonAsync<JsonElement>($"/api/tasks/{taskId}");
        var myPerms = taskDetail.GetProperty("myPermissions").EnumerateArray().Select(e => e.GetString()).ToHashSet();
        Assert.Contains("task.edit", myPerms);
        Assert.DoesNotContain("task.comment", myPerms);

        // 10. Private 硬护栏不可被 Scheme 或个人 Override 绕过
        var privateProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Private Secret",
            keyPrefix = "PRV",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, privateProjRes.StatusCode);
        var privateProjectId = (await privateProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await ownerClient.PutAsJsonAsync($"/api/projects/{privateProjectId}/permission-scheme", new { permissionSchemeId = customSchemeId });
        await ownerClient.PutAsJsonAsync($"/api/projects/{privateProjectId}/permission-overrides/{guestId}", new
        {
            items = new object[]
            {
                new { permissionKey = "project.view", effect = "Allow", reason = "试图绕过私有护栏" }
            }
        });
        var guestPrivateExplain = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/projects/{privateProjectId}/permissions/explain?principalId={guestId}");
        Assert.True(guestPrivateExplain.GetProperty("isPrivateGuardActive").GetBoolean());
        var guestPrivateView = guestPrivateExplain.GetProperty("items").EnumerateArray().First(i => i.GetProperty("permissionKey").GetString() == "project.view");
        Assert.False(guestPrivateView.GetProperty("allowed").GetBoolean());

        var guestStarPrivate = await guestClient.PutAsync($"/api/projects/{privateProjectId}/star", null);
        Assert.Equal(HttpStatusCode.Forbidden, guestStarPrivate.StatusCode);

        // 11. 验证授权审计日志记录了关键操作，且 Guest 不可访问（403）
        var guestAuditRes = await guestClient.GetAsync($"/api/workspaces/{wsId}/authz-audit");
        Assert.Equal(HttpStatusCode.Forbidden, guestAuditRes.StatusCode);

        var auditItems = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/workspaces/{wsId}/authz-audit?limit=100");
        var actions = auditItems.EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToHashSet();
        Assert.Contains("workspace.member_upserted", actions);
        Assert.Contains("project.scheme_changed", actions);
        Assert.Contains("project.overrides_replaced", actions);

        // 12. 权限回收：移除 dev 的 workspace 成员关系应级联清空个人 Override
        var removeDevRes = await ownerClient.DeleteAsync($"/api/workspaces/{wsId}/members/{devId}");
        Assert.Equal(HttpStatusCode.NoContent, removeDevRes.StatusCode);

        var overridesAfterRemove = await ownerClient.GetFromJsonAsync<JsonElement>($"/api/projects/{projectId}/permission-overrides?principalId={devId}");
        Assert.Equal(0, overridesAfterRemove.GetArrayLength());

        // owner 本人仍可正常访问
        var ownerProjects = await ownerClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.Contains(ownerProjects.EnumerateArray(), p => p.GetProperty("id").GetGuid() == projectId);
        Assert.NotEqual(Guid.Empty, ownerId);
    }
}
