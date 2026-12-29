using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class TaskParentProjectionTests
{
    [Fact]
    public async Task ListTasks_ProjectsParentDisplayKeyAndTitle_EvenWhenParentFilteredOut()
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
            name = "WBS Projection Project",
            keyPrefix = "WBS"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var parentRes = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "主工作包：鉴权链路重构",
            priority = "Low"
        });
        Assert.Equal(HttpStatusCode.OK, parentRes.StatusCode);
        var parentJson = await parentRes.Content.ReadFromJsonAsync<JsonElement>();
        var parentId = parentJson.GetProperty("id").GetGuid();
        var parentDisplayKey = parentJson.GetProperty("displayKey").GetString()!;

        var childRes = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "实现 OIDC 回调校验",
            priority = "High",
            parentTaskId = parentId
        });
        Assert.Equal(HttpStatusCode.OK, childRes.StatusCode);
        var childId = (await childRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var standaloneRes = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "独立运维任务",
            priority = "Medium"
        });
        Assert.Equal(HttpStatusCode.OK, standaloneRes.StatusCode);
        var standaloneId = (await standaloneRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 全量列表：父与独立任务无 parentDisplayKey/parentTitle，子任务正确投影
        var allRes = await client.GetAsync($"/api/tasks?projectId={projId}");
        Assert.Equal(HttpStatusCode.OK, allRes.StatusCode);
        var allItems = (await allRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items")
            .EnumerateArray()
            .ToDictionary(x => x.GetProperty("id").GetGuid());

        Assert.Equal(parentDisplayKey, allItems[childId].GetProperty("parentDisplayKey").GetString());
        Assert.Equal("主工作包：鉴权链路重构", allItems[childId].GetProperty("parentTitle").GetString());
        Assert.Equal(JsonValueKind.Null, allItems[parentId].GetProperty("parentDisplayKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, allItems[parentId].GetProperty("parentTitle").ValueKind);
        Assert.Equal(JsonValueKind.Null, allItems[standaloneId].GetProperty("parentDisplayKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, allItems[standaloneId].GetProperty("parentTitle").ValueKind);

        // 2. 筛选条件将父任务排除出当前页后，子任务依然携带 parentDisplayKey 与 parentTitle
        var filteredRes = await client.GetAsync(
            $"/api/tasks?projectId={projId}&jql={Uri.EscapeDataString("priority = High")}");
        Assert.Equal(HttpStatusCode.OK, filteredRes.StatusCode);
        var filteredItems = (await filteredRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items")
            .EnumerateArray()
            .ToList();

        Assert.Single(filteredItems);
        Assert.Equal(childId, filteredItems[0].GetProperty("id").GetGuid());
        Assert.Equal(parentDisplayKey, filteredItems[0].GetProperty("parentDisplayKey").GetString());
        Assert.Equal("主工作包：鉴权链路重构", filteredItems[0].GetProperty("parentTitle").GetString());
    }
}
