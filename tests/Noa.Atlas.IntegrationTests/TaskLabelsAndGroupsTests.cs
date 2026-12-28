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

        // 1. 默认工作空间已自动播种默认标签集及 8 个默认标签（5 个 type 互斥组 + 3 个普通标签）
        var defaultLabelsRes = await client.GetAsync("/api/labels");
        Assert.Equal(HttpStatusCode.OK, defaultLabelsRes.StatusCode);
        var defaultLabels = (await defaultLabelsRes.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToList();

        Assert.Equal(8, defaultLabels.Count);
        Assert.All(defaultLabels, l => Assert.True(l.GetProperty("labelSetId").GetGuid() != Guid.Empty));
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

        // 2. 新建 Workspace 自动播种同一套默认标签集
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
    public async Task LabelCrud_Permissions_CaseInsensitiveUniqueness_AndLabelSetVisibility_WorkEndToEnd()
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

        var memberSession = await AuthTestHelpers.LoginAsync(anon, "labelmember", "LabelPassword!123");
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PutAsJsonAsync(
            $"/api/workspaces/{wsId}/members/{memberSession.PrincipalId}",
            new { role = "Member" })).StatusCode);

        var memberClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(memberClient, memberSession.AccessToken);
        memberClient.DefaultRequestHeaders.Add("X-Workspace-Id", wsId.ToString());

        // 1. 普通成员无权在模板库创建标签或标签集
        var forbiddenWsLabel = await memberClient.PostAsJsonAsync("/api/labels", new
        {
            name = "unauthorized-ws",
            color = "#3b82f6"
        });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenWsLabel.StatusCode);

        var forbiddenLabelSet = await memberClient.PostAsJsonAsync("/api/label-sets", new
        {
            name = "Unauthorized Set"
        });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenLabelSet.StatusCode);

        // 2. Admin 在默认标签集创建标签，同标签集内大小写不敏感重名返回 409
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

        // 3. 创建两个具名标签集（SetA / SetB）并分别挂到 projA / projB
        var setAId = (await (await adminClient.PostAsJsonAsync("/api/label-sets", new
        {
            name = "Frontend Set"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var setBId = (await (await adminClient.PostAsJsonAsync("/api/label-sets", new
        {
            name = "Backend Set"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var createSetALabel = await adminClient.PostAsJsonAsync("/api/labels", new
        {
            labelSetId = setAId,
            name = "WebUI",
            color = "#0ea5e9"
        });
        Assert.Equal(HttpStatusCode.Created, createSetALabel.StatusCode);
        var setALabelId = (await createSetALabel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 不同标签集可同名，同一标签集大小写不敏感重名返回 409
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.PostAsJsonAsync("/api/labels", new
        {
            labelSetId = setAId,
            name = "webui",
            color = "#0ea5e9"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await adminClient.PostAsJsonAsync("/api/labels", new
        {
            labelSetId = setBId,
            name = "BackendOnly",
            color = "#6366f1"
        })).StatusCode);

        var projAId = (await (await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Label Project A",
            keyPrefix = "LBA",
            visibility = "Workspace",
            labelSetId = setAId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var projBId = (await (await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Label Project B",
            keyPrefix = "LBB",
            visibility = "Workspace",
            labelSetId = setBId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 4. GET /api/labels?projectId=... 严格按项目生效标签集返回，彼此隔离
        var projAVisible = (await (await memberClient.GetAsync($"/api/labels?projectId={projAId}"))
            .Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Select(x => x.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("WebUI", projAVisible);
        Assert.DoesNotContain("BackendOnly", projAVisible);
        Assert.DoesNotContain("Security", projAVisible);

        var setBVisible = (await (await memberClient.GetAsync($"/api/labels?labelSetId={setBId}"))
            .Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Select(x => x.GetProperty("name").GetString())
            .ToList();
        Assert.Contains("BackendOnly", setBVisible);
        Assert.DoesNotContain("WebUI", setBVisible);

        // 5. 更新与删除权限校验（仅 Workspace Admin 可操作）
        Assert.Equal(HttpStatusCode.Forbidden, (await memberClient.PatchAsJsonAsync($"/api/labels/{wsLabelId}", new { name = "Hacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await memberClient.DeleteAsync($"/api/labels/{wsLabelId}")).StatusCode);

        var patchLabel = await adminClient.PatchAsJsonAsync($"/api/labels/{setALabelId}", new
        {
            name = "FrontendUI",
            color = "emerald"
        });
        Assert.Equal(HttpStatusCode.OK, patchLabel.StatusCode);
        var updatedLabel = await patchLabel.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FrontendUI", updatedLabel.GetProperty("name").GetString());
        Assert.Equal("emerald", updatedLabel.GetProperty("color").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/labels/{setALabelId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/labels/{wsLabelId}")).StatusCode);
    }

    [Fact]
    public async Task TaskTagging_ExclusiveGroups_CrossProjectMoveReconciliation_AndJqlLabels_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        // 获取默认标签集并克隆一份用于源项目（再额外增加专属标签 src-exclusive）
        var sets = (await (await client.GetAsync("/api/label-sets")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToList();
        var defaultSetId = sets.Single(s => s.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();

        var srcSetRes = await client.PostAsJsonAsync($"/api/label-sets/{defaultSetId}/clone", new
        {
            name = "Source Custom Set"
        });
        Assert.Equal(HttpStatusCode.Created, srcSetRes.StatusCode);
        var srcSet = await srcSetRes.Content.ReadFromJsonAsync<JsonElement>();
        var srcSetId = srcSet.GetProperty("id").GetGuid();

        var srcExclusiveId = (await (await client.PostAsJsonAsync("/api/labels", new
        {
            labelSetId = srcSetId,
            name = "src-exclusive",
            color = "#a855f7"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var srcLabels = (await (await client.GetAsync($"/api/labels?labelSetId={srcSetId}")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToDictionary(l => l.GetProperty("name").GetString()!, l => l.GetProperty("id").GetGuid());

        var defaultLabels = (await (await client.GetAsync($"/api/labels?labelSetId={defaultSetId}")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToDictionary(l => l.GetProperty("name").GetString()!, l => l.GetProperty("id").GetGuid());

        var projAId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Move Source Project",
            keyPrefix = "SRC",
            labelSetId = srcSetId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // projB 继承默认标签集
        var projBId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Move Target Project",
            keyPrefix = "DST"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 创建任务时带初始标签（Epic + needs-info + src-exclusive）
        var task1Res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projAId,
            title = "Tagged Task 1",
            labelIds = new[] { srcLabels["Epic"], srcLabels["needs-info"], srcExclusiveId }
        });
        Assert.Equal(HttpStatusCode.OK, task1Res.StatusCode);
        var task1 = await task1Res.Content.ReadFromJsonAsync<JsonElement>();
        var task1Key = task1.GetProperty("displayKey").GetString()!;
        var initialLabels = task1.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToHashSet();
        Assert.Equal(["Epic", "needs-info", "src-exclusive"], initialLabels);

        // 2. 互斥组自动替换：addLabelIds=[Bug] 自动替换同 groupKey("type") 的 Epic
        var addBugRes = await client.PatchAsJsonAsync($"/api/tasks/{task1Key}", new
        {
            addLabelIds = new[] { srcLabels["Bug"] }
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

        // 4. 跨项目移动任务（SRC -> DST，不同标签集）：同名标签（Bug、needs-info）自动映射到目标标签集，独有标签 src-exclusive 自动清理，并追加目标集合的 ready
        var moveRes = await client.PatchAsJsonAsync($"/api/tasks/{task1Key}", new
        {
            moveToProjectId = projBId,
            addLabelIds = new[] { defaultLabels["ready"] }
        });
        Assert.Equal(HttpStatusCode.OK, moveRes.StatusCode);
        var moved = await moveRes.Content.ReadFromJsonAsync<JsonElement>();
        var movedKey = moved.GetProperty("displayKey").GetString()!;
        var movedLabels = moved.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToHashSet();
        Assert.Equal(["Bug", "needs-info", "ready"], movedLabels);
        var latestLabelAudit = moved.GetProperty("activities").EnumerateArray()
            .First(a => a.GetProperty("action").GetString() == "LABELS_CHANGED");
        Assert.DoesNotContain("src-exclusive", latestLabelAudit.GetProperty("newValue").GetString() ?? string.Empty);

        // 5. JQL label 过滤与 /api/jql/schema
        var task2Key = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projBId,
            title = "Story Task 2",
            labelIds = new[] { defaultLabels["Story"], defaultLabels["ready"] }
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        var task3Key = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projBId,
            title = "Unlabeled Task 3"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        var schemaRes = await client.GetAsync("/api/jql/schema");
        Assert.Equal(HttpStatusCode.OK, schemaRes.StatusCode);
        var schema = await schemaRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(schema.GetProperty("fields").EnumerateArray(), f => f.GetString() == "label");

        Assert.Equal([movedKey], await QueryKeysAsync(client, projBId, "label = \"bug\""));
        Assert.Equal(new HashSet<string> { task2Key, task3Key }, (await QueryKeysAsync(client, projBId, "label != \"Bug\"")).ToHashSet());
        Assert.Equal([task2Key], await QueryKeysAsync(client, projBId, "label IN (\"epic\", \"STORY\")"));
        Assert.Equal([task3Key], await QueryKeysAsync(client, projBId, "label IS EMPTY"));
        Assert.Equal(new HashSet<string> { movedKey, task2Key }, (await QueryKeysAsync(client, projBId, "label IS NOT EMPTY")).ToHashSet());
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
