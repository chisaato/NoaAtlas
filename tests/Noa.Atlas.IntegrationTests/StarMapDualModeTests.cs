using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class StarMapDualModeTests
{
    [Fact]
    public async Task FocusMode_EnforcesDepthAndFanoutLimits_AndIgnoresWindowDays()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var projRes = await client.PostAsJsonAsync("/api/projects", new { name = "Focus Graph", keyPrefix = "FOC" });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var hub = await CreateTaskAsync(client, projId, "Hub Task");

        // 创建 5 个下游关联任务 + 1 个很久以前关闭的上游阻塞任务
        var downstreamIds = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            var t = await CreateTaskAsync(client, projId, $"Downstream {i}");
            downstreamIds.Add(t.Id);
            var linkRes = await client.PostAsJsonAsync($"/api/tasks/{hub.Key}/links", new
            {
                targetIdOrKey = t.Key,
                linkTypeKey = "blocks"
            });
            Assert.Equal(HttpStatusCode.OK, linkRes.StatusCode);
        }

        var oldBlocker = await CreateTaskAsync(client, projId, "Old Historical Blocker");
        var oldLink = await client.PostAsJsonAsync($"/api/tasks/{oldBlocker.Key}/links", new
        {
            targetIdOrKey = hub.Key,
            linkTypeKey = "blocks"
        });
        Assert.Equal(HttpStatusCode.OK, oldLink.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{oldBlocker.Key}", new
        {
            targetCategory = "Closed",
            resolution = "Completed"
        })).StatusCode);

        // 将 oldBlocker 时间回拨到 120 天前，验证 Focus 模式不受 windowDays 限制
        await BackdateTaskAsync(factory, oldBlocker.Id, DateTimeOffset.UtcNow.AddDays(-120));

        // Focus 模式：maxFanoutPerNode=2，下游 5 个节点应只保留 2 个，omittedFanoutCount=3，truncated=true
        var focusRes = await client.GetAsync($"/api/starmap?mode=focus&rootTask={hub.Key}&maxDepth=1&maxFanoutPerNode=2&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, focusRes.StatusCode);
        var focus = await focusRes.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("focus", focus.GetProperty("mode").GetString());
        Assert.False(focus.GetProperty("isCached").GetBoolean());
        Assert.Equal(2, focus.GetProperty("maxFanoutPerNode").GetInt32());
        Assert.Equal(3, focus.GetProperty("omittedFanoutCount").GetInt32());
        Assert.True(focus.GetProperty("truncated").GetBoolean());

        var nodeIds = focus.GetProperty("nodes").EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid())
            .ToHashSet();
        Assert.Contains(hub.Id, nodeIds);
        Assert.Contains(oldBlocker.Id, nodeIds);
        Assert.Equal(2, downstreamIds.Count(nodeIds.Contains));
    }

    [Fact]
    public async Task OverviewMode_AppliesWindowDays_AndCachesSnapshotWithForceRefresh()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var projRes = await client.PostAsJsonAsync("/api/projects", new { name = "Overview Graph", keyPrefix = "OVR" });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var activeTask = await CreateTaskAsync(client, projId, "Active Task");
        var recentClosed = await CreateTaskAsync(client, projId, "Recent Closed");
        var oldClosed = await CreateTaskAsync(client, projId, "Old Closed");

        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{recentClosed.Key}", new
        {
            targetCategory = "Closed",
            resolution = "Completed"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{oldClosed.Key}", new
        {
            targetCategory = "Closed",
            resolution = "Completed"
        })).StatusCode);

        await BackdateTaskAsync(factory, oldClosed.Id, DateTimeOffset.UtcNow.AddDays(-90));

        // 1. 首次查询 Overview (windowDays=30, includeClosed=true)：保留 activeTask + recentClosed，排除 90 天前的 oldClosed，isCached=false
        var firstRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, firstRes.StatusCode);
        var first = await firstRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("overview", first.GetProperty("mode").GetString());
        Assert.False(first.GetProperty("isCached").GetBoolean());
        Assert.Equal(30, first.GetProperty("windowDays").GetInt32());

        var firstIds = first.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).ToHashSet();
        Assert.Contains(activeTask.Id, firstIds);
        Assert.Contains(recentClosed.Id, firstIds);
        Assert.DoesNotContain(oldClosed.Id, firstIds);

        // 2. 紧接着相同参数再次请求应命中缓存 isCached=true
        var secondRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, secondRes.StatusCode);
        var second = await secondRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(second.GetProperty("isCached").GetBoolean());

        // 3. forceRefresh=true 首次允许绕过缓存重算（isCached=false），紧接着 15s 冷却内再次 forceRefresh 返回缓存快照
        var refreshedRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true&forceRefresh=true");
        Assert.Equal(HttpStatusCode.OK, refreshedRes.StatusCode);
        var refreshed = await refreshedRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(refreshed.GetProperty("isCached").GetBoolean());

        var throttledRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true&forceRefresh=true");
        Assert.Equal(HttpStatusCode.OK, throttledRes.StatusCode);
        var throttled = await throttledRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(throttled.GetProperty("isCached").GetBoolean());

        // 4. windowDays=0 仅保留未关闭活跃任务
        var activeOnlyRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=0&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, activeOnlyRes.StatusCode);
        var activeOnlyIds = (await activeOnlyRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).ToHashSet();
        Assert.Contains(activeTask.Id, activeOnlyIds);
        Assert.DoesNotContain(recentClosed.Id, activeOnlyIds);
        Assert.DoesNotContain(oldClosed.Id, activeOnlyIds);
    }

    private static async Task<(Guid Id, string Key)> CreateTaskAsync(HttpClient client, Guid projectId, string title)
    {
        var res = await client.PostAsJsonAsync("/api/tasks", new { projectId, title });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), body.GetProperty("displayKey").GetString()!);
    }

    private static async Task BackdateTaskAsync(AtlasWebApplicationFactory factory, Guid taskId, DateTimeOffset timestamp)
    {
        using var scope = factory.Services.CreateScope();
        var connStr = scope.ServiceProvider.GetRequiredService<IConfiguration>()
            .GetSection("ConnectionStrings:Default").Value!;
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE issues.tasks SET updated_at = @ts, closed_at = @ts WHERE id = @id";
        cmd.Parameters.AddWithValue("ts", timestamp);
        cmd.Parameters.AddWithValue("id", taskId);
        await cmd.ExecuteNonQueryAsync();
    }
}
