using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class TaskSearchTests
{
    [Fact]
    public async Task MultiWordAndSearch_MatchesAcrossTitleDescriptionCommentsAndCombinesWithJql()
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
            name = "Search Project",
            keyPrefix = "SRCH"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 任务 1：标题含 OIDC，正文含回调，优先级 High
        var t1Res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "修复 OIDC 登录流程",
            descriptionMd = "处理第三方授权后的回调参数校验失败问题。",
            priority = "High"
        });
        Assert.Equal(HttpStatusCode.OK, t1Res.StatusCode);
        var t1 = await t1Res.Content.ReadFromJsonAsync<JsonElement>();
        var t1Id = t1.GetProperty("id").GetGuid();
        var t1Number = t1.GetProperty("number").GetInt64();

        // 任务 2：标题含 OIDC，正文无回调，但评论含回调与独特口令，优先级 Low
        var t2Res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "OIDC Token 刷新机制",
            descriptionMd = "后台定时刷新访问令牌。",
            priority = "Low"
        });
        Assert.Equal(HttpStatusCode.OK, t2Res.StatusCode);
        var t2 = await t2Res.Content.ReadFromJsonAsync<JsonElement>();
        var t2Id = t2.GetProperty("id").GetGuid();

        var commentRes = await client.PostAsJsonAsync($"/api/tasks/{t2Id}/activities", new
        {
            contentMd = "排查发现回调地址在反向代理场景下丢失，错误码 CallbackSentinel42。"
        });
        Assert.Equal(HttpStatusCode.OK, commentRes.StatusCode);

        // 任务 3：标题仅含 OIDC，无回调
        var t3Res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "OIDC 配置文档补全",
            descriptionMd = "补充 Keycloak 接入指南。",
            priority = "High"
        });
        Assert.Equal(HttpStatusCode.OK, t3Res.StatusCode);

        // 1. 多词非连续 AND：应同时命中 t1（标题+正文）与 t2（标题+评论），不命中 t3
        var andRes = await client.GetAsync($"/api/tasks?projectId={projId}&q={Uri.EscapeDataString("oidc 回调")}");
        Assert.Equal(HttpStatusCode.OK, andRes.StatusCode);
        var andIds = ReadTaskIds(await andRes.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Contains(t1Id, andIds);
        Assert.Contains(t2Id, andIds);
        Assert.DoesNotContain(t3Res.IsSuccessStatusCode ? (await t3Res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid() : Guid.Empty, andIds);
        Assert.Equal(2, andIds.Count);

        // 2. 单词大小写不敏感命中评论内容
        var commentOnlyRes = await client.GetAsync($"/api/tasks?projectId={projId}&q={Uri.EscapeDataString("callbacksentinel42")}");
        Assert.Equal(HttpStatusCode.OK, commentOnlyRes.StatusCode);
        var commentOnlyIds = ReadTaskIds(await commentOnlyRes.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Single(commentOnlyIds);
        Assert.Equal(t2Id, commentOnlyIds[0]);

        // 3. q 与 jql 同时叠加过滤（仅保留 priority = High 的多词命中项）
        var combinedRes = await client.GetAsync(
            $"/api/tasks?projectId={projId}&jql={Uri.EscapeDataString("priority = High")}&q={Uri.EscapeDataString("oidc 回调")}");
        Assert.Equal(HttpStatusCode.OK, combinedRes.StatusCode);
        var combinedIds = ReadTaskIds(await combinedRes.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Single(combinedIds);
        Assert.Equal(t1Id, combinedIds[0]);

        // 4. 数字词条（带 # 前缀）+ 关键词 AND 组合命中
        var numRes = await client.GetAsync(
            $"/api/tasks?projectId={projId}&q={Uri.EscapeDataString($"#{t1Number} 回调")}");
        Assert.Equal(HttpStatusCode.OK, numRes.StatusCode);
        var numIds = ReadTaskIds(await numRes.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Single(numIds);
        Assert.Equal(t1Id, numIds[0]);
    }

    private static List<Guid> ReadTaskIds(JsonElement page)
    {
        return page.GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())
            .ToList();
    }
}
