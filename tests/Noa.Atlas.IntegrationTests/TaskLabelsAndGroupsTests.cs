using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class TaskLabelsAndGroupsTests
{
    [Fact]
    public async Task DefaultWorkspaceSeeding_AndNewWorkspaceSeeding_AreIdempotentAndComplete()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        // 1. 默认工作空间已自动播种 8 个默认标签（5 个 type 互斥组 + 3 个普通标签）
        var defaultLabelsRes = await client.GetAsync("/api/labels");
        Assert.Equal(HttpStatusCode.OK, defaultLabelsRes.StatusCode);
        var defaultLabels = (await defaultLabelsRes.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToList();

        Assert.Equal(8, defaultLabels.Count);
        var typeLabels = defaultLabels
            .Where(l => l.GetProperty("groupKey").GetString() == "type")
            .Select(l => l.GetProperty("name").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(["Epic", "Story", "Feature", "Bug", "Chore"], typeLabels);
        Assert.All(
            defaultLabels.Where(l => l.GetProperty("groupKey").GetString() == "type"),
            l => Assert.Equal("类型", l.GetProperty("groupName").GetString()));

        var ungroupedNames = defaultLabels
            .Where(l => l.GetProperty("groupKey").ValueKind == JsonValueKind.Null)
            .Select(l => l.GetProperty("name").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(["needs-info", "ready", "tech-debt"], ungroupedNames);

        // 2. 新建 Workspace 自动播种同一套默认标签
        var wsCreateRes = await client.PostAsJsonAsync("/api/workspaces", new
        {
            name = "Label Seeded Workspace",
            description = "Testing default label seeding"
        });
        Assert.Equal(HttpStatusCode.Created, wsCreateRes.StatusCode);
        var newWsId = (await wsCreateRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        using var wsReq = new HttpRequestMessage(HttpMethod.Get, "/api/labels");
        wsReq.Headers.Add("X-Noa-Workspace-Id", newWsId.ToString());
        var newWsLabelsRes = await client.SendAsync(wsReq);
        Assert.Equal(HttpStatusCode.OK, newWsLabelsRes.StatusCode);
        var newWsLabels = (await newWsLabelsRes.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToList();
        Assert.Equal(8, newWsLabels.Count);
        Assert.All(newWsLabels, l => Assert.Equal("workspace", l.GetProperty("scope").GetString()));
    }

    [Fact]
    public async Task LabelCrud_Permissions_CaseInsensitiveUniqueness_AndScopeVisibility_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var workspaces = await adminClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        // 创建普通成员（Workspace Member）
        var createMemberRes = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username = "labelmember",
            displayName = "Label Member",
            email = "labelmember@noa.test",
            password = "LabelPassword!123",
            isInstanceAdmin = false
        });
        Assert.Equal(HttpStatusCode.Created, createMemberRes.StatusCode);
        var memberPrincipalId = (await createMemberRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("principalId").GetGuid();

        var memberSession = await AuthTestHelpers.LoginAsync(anon, "labelmember", "LabelPassword!123");
        var memberClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(memberClient, memberSession.AccessToken);

        // 1. 普通成员无权创建 Workspace 级标签
        var forbiddenWsLabel = await memberClient.PostAsJsonAsync("/api/labels", new
        {
            name = "unauthorized-ws",
            color = "#3b82f6"
        });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenWsLabel.StatusCode);

        // 2. Admin 创建 Workspace 级标签，大小写不敏感重名返回 409
        var createWsLabel = await adminClient.PostAsJsonAsync("/api/labels", new
        {
            name = "Security",
            color = "#dc2626",
            description = "安全相关",
            groupKey = "domain",
            groupName = "领域",
            sortOrder = 60
        });
        Assert.Equal(HttpStatusCode.Created, createWsLabel.StatusCode);
        var wsLabel = await createWsLabel.Content.ReadFromJsonAsync<JsonElement>();
        var wsLabelId = wsLabel.GetProperty("id").GetGuid();
        Assert.Equal("workspace", wsLabel.GetProperty("scope").GetString());

        var dupWsLabel = await adminClient.PostAsJsonAsync("/api/labels", new
        {
            name = "security",
            color = "#ef4444"
        });
        Assert.Equal(HttpStatusCode.Conflict, dupWsLabel.StatusCode);
        Assert.Equal("label_already_exists", (await dupWsLabel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 3. 创建两个项目：projA（member 仅 Member 权限）、projB（member 拥有 Admin 权限）
        var projAId = (await (await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Label Project A",
            keyPrefix = "LBA",
            visibility = "Workspace"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var projBId = (await (await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Label Project B",
            keyPrefix = "LBB",
            visibility = "Workspace"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PutAsJsonAsync($"/api/projects/{projBId}/acl", new
        {
            principalId = memberPrincipalId,
            role = "Admin"
        })).StatusCode);

        // member 对 projA 无 Admin 权限，创建项目专属标签返回 403
        var forbiddenProjLabel = await memberClient.PostAsJsonAsync("/api/labels", new
        {
            projectId = projAId,
            name = "proj-a-tag",
            color = "#10b981"
        });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenProjLabel.StatusCode);

        // member 对 projB 拥有 Admin 权限，可创建、更新与删除项目专属标签
        var createProjBLabel = await memberClient.PostAsJsonAsync("/api/labels", new
        {
            projectId = projBId,
            name = "Frontend",
            color = "#0ea5e9"
        });
        Assert.Equal(HttpStatusCode.Created, createProjBLabel.StatusCode);
        var projBLabel = await createProjBLabel.Content.ReadFromJsonAsync<JsonElement>();
        var projBLabelId = projBLabel.GetProperty("id").GetGuid();
        Assert.Equal("project", projBLabel.GetProperty("scope").GetString());

        // 同项目内大小写不敏感重名返回 409
        var dupProjBLabel = await memberClient.PostAsJsonAsync("/api/labels", new
        {
            projectId = projBId,
            name = "FRONTEND",
            color = "#0ea5e9"
        });
        Assert.Equal(HttpStatusCode.Conflict, dupProjBLabel.StatusCode);

        // 4. GET /api/labels?projectId=projB 包含 Workspace 标签 + projB 标签，不含 projA 标签
        var createProjALabel = await adminClient.PostAsJsonAsync("/api/labels", new
        {
            projectId = projAId,
            name = "BackendOnly",
            color = "#6366f1"
        });
        Assert.Equal(HttpStatusCode.Created, createProjALabel.StatusCode);

        var projBVisible = (await (await memberClient.GetAsync($"/api/labels?projectId={projBId}"))
            .Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Select(x => x.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("Security", projBVisible);
        Assert.Contains("Frontend", projBVisible);
        Assert.DoesNotContain("BackendOnly", projBVisible);

        // 5. 更新与删除权限校验
        Assert.Equal(HttpStatusCode.Forbidden, (await memberClient.PatchAsJsonAsync($"/api/labels/{wsLabelId}", new { name = "Hacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await memberClient.DeleteAsync($"/api/labels/{wsLabelId}")).StatusCode);

        var patchProjB = await memberClient.PatchAsJsonAsync($"/api/labels/{projBLabelId}", new
        {
            name = "WebUI",
            color = "emerald"
        });
        Assert.Equal(HttpStatusCode.OK, patchProjB.StatusCode);
        var updatedProjB = await patchProjB.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("WebUI", updatedProjB.GetProperty("name").GetString());
        Assert.Equal("emerald", updatedProjB.GetProperty("color").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await memberClient.DeleteAsync($"/api/labels/{projBLabelId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/labels/{wsLabelId}")).StatusCode);
    }

    [Fact]
    public async Task TaskTagging_ExclusiveGroups_CrossProjectMoveCleanup_AndJqlLabels_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projAId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Move Source Project",
            keyPrefix = "SRC"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var projBId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Move Target Project",
            keyPrefix = "DST"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 获取默认 Workspace 标签 ID
        var wsLabels = (await (await client.GetAsync("/api/labels")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToDictionary(l => l.GetProperty("name").GetString()!, l => l.GetProperty("id").GetGuid());

        var epicId = wsLabels["Epic"];
        var storyId = wsLabels["Story"];
        var bugId = wsLabels["Bug"];
        var needsInfoId = wsLabels["needs-info"];
        var readyId = wsLabels["ready"];

        // 创建 projA 专属标签
        var projALabelId = (await (await client.PostAsJsonAsync("/api/labels", new
        {
            projectId = projAId,
            name = "src-exclusive",
            color = "#a855f7"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 创建任务时带初始标签（Epic + needs-info + src-exclusive）
        var task1Res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projAId,
            title = "Tagged Task 1",
            labelIds = new[] { epicId, needsInfoId, projALabelId }
        });
        Assert.Equal(HttpStatusCode.OK, task1Res.StatusCode);
        var task1 = await task1Res.Content.ReadFromJsonAsync<JsonElement>();
        var task1Key = task1.GetProperty("displayKey").GetString()!;
        var initialLabels = task1.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToHashSet();
        Assert.Equal(["Epic", "needs-info", "src-exclusive"], initialLabels);

        // 2. 互斥组自动替换：addLabelIds=[Bug] 应自动替换同 groupKey("type") 的 Epic，保留 needs-info 与 src-exclusive，并记录 LABELS_CHANGED
        var addBugRes = await client.PatchAsJsonAsync($"/api/tasks/{task1Key}", new
        {
            addLabelIds = new[] { bugId }
        });
        Assert.Equal(HttpStatusCode.OK, addBugRes.StatusCode);
        var afterBug = await addBugRes.Content.ReadFromJsonAsync<JsonElement>();
        var labelsAfterBug = afterBug.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToHashSet();
        Assert.Equal(["Bug", "needs-info", "src-exclusive"], labelsAfterBug);
        Assert.Contains(
            afterBug.GetProperty("activities").EnumerateArray(),
            a => a.GetProperty("action").GetString() == "LABELS_CHANGED");

        // 3. 列表接口同样返回 labels 徽章数组
        var listRes = await client.GetFromJsonAsync<JsonElement>($"/api/tasks?projectId={projAId}");
        var listItem = listRes.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("displayKey").GetString() == task1Key);
        var listLabelNames = listItem.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToHashSet();
        Assert.Equal(["Bug", "needs-info", "src-exclusive"], listLabelNames);

        // 4. 跨项目移动任务（SRC -> DST）同时 addLabelIds：保留 Workspace 标签、追加新标签，清理源项目专属标签且审计记录不含已删源项目标签
        var moveRes = await client.PatchAsJsonAsync($"/api/tasks/{task1Key}", new
        {
            moveToProjectId = projBId,
            addLabelIds = new[] { readyId }
        });
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);
        var moved = await moveRes.Content.ReadFromJsonAsync<JsonElement>();
        var movedKey = moved.GetProperty("displayKey").GetString()!;
        var movedLabels = moved.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToHashSet();
        Assert.Equal(["Bug", "needs-info", "ready"], movedLabels);
        var latestLabelAudit = moved.GetProperty("activities").EnumerateArray()
            .First(a => a.GetProperty("action").GetString() == "LABELS_CHANGED");
        Assert.DoesNotContain("src-exclusive", latestLabelAudit.GetProperty("newValue").GetString() ?? string.Empty);

        // 5. 再创建两个任务用于验证 JQL label 过滤与 /api/jql/schema
        var task2Key = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projBId,
            title = "Story Task 2",
            labelIds = new[] { storyId, readyId }
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        var task3Key = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projBId,
            title = "Unlabeled Task 3"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        // GET /api/jql/schema 暴露 label 字段与运算符
        var schemaRes = await client.GetAsync("/api/jql/schema");
        Assert.Equal(HttpStatusCode.OK, schemaRes.StatusCode);
        var schema = await schemaRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(schema.GetProperty("fields").EnumerateArray(), f => f.GetString() == "label");
        var labelSchema = schema.GetProperty("fieldSchemas").EnumerateArray()
            .Single(f => f.GetProperty("name").GetString() == "label");
        Assert.True(labelSchema.GetProperty("supportsEmpty").GetBoolean());
        var labelOps = labelSchema.GetProperty("operators").EnumerateArray().Select(o => o.GetString()).ToHashSet();
        Assert.Contains("=", labelOps);
        Assert.Contains("!=", labelOps);
        Assert.Contains("IN", labelOps);
        Assert.Contains("IS EMPTY", labelOps);
        Assert.Contains("IS NOT EMPTY", labelOps);

        // JQL: label = "bug"（大小写不敏感）
        var eqBug = await QueryKeysAsync(client, projBId, "label = \"bug\"");
        Assert.Equal([movedKey], eqBug);

        // JQL: label != "Bug"
        var neBug = await QueryKeysAsync(client, projBId, "label != \"Bug\"");
        Assert.Equal(new HashSet<string> { task2Key, task3Key }, neBug.ToHashSet());

        // JQL: label IN ("epic", "STORY")
        var inLabels = await QueryKeysAsync(client, projBId, "label IN (\"epic\", \"STORY\")");
        Assert.Equal([task2Key], inLabels);

        // JQL: label IS EMPTY
        var emptyLabels = await QueryKeysAsync(client, projBId, "label IS EMPTY");
        Assert.Equal([task3Key], emptyLabels);

        // JQL: label IS NOT EMPTY
        var nonEmptyLabels = await QueryKeysAsync(client, projBId, "label IS NOT EMPTY");
        Assert.Equal(new HashSet<string> { movedKey, task2Key }, nonEmptyLabels.ToHashSet());
    }

    private static async Task<List<string>> QueryKeysAsync(HttpClient client, Guid projectId, string jql)
    {
        var res = await client.GetAsync($"/api/tasks?projectId={projectId}&jql={Uri.EscapeDataString(jql)}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("items")
            .EnumerateArray()
            .Select(t => t.GetProperty("displayKey").GetString()!)
            .ToList();
    }
}
