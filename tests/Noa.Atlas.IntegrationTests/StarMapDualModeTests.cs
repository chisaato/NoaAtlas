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
        Assert.Equal(JsonValueKind.Null, focus.GetProperty("snapshotStatus").ValueKind);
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

        // 1. 首次查询 Overview (windowDays=30, includeClosed=true)：同步落库 Ready，保留 activeTask + recentClosed，排除 90 天前的 oldClosed
        var firstRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, firstRes.StatusCode);
        var first = await firstRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("overview", first.GetProperty("mode").GetString());
        Assert.False(first.GetProperty("isCached").GetBoolean());
        Assert.Equal("Ready", first.GetProperty("snapshotStatus").GetString());
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("snapshotCompletedAt").ValueKind);
        Assert.Equal(30, first.GetProperty("windowDays").GetInt32());

        var firstIds = first.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).ToHashSet();
        Assert.Contains(activeTask.Id, firstIds);
        Assert.Contains(recentClosed.Id, firstIds);
        Assert.DoesNotContain(oldClosed.Id, firstIds);

        // 2. 紧接着相同参数再次请求应命中数据库持久化快照 isCached=true
        var secondRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, secondRes.StatusCode);
        var second = await secondRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(second.GetProperty("isCached").GetBoolean());
        Assert.Equal("Ready", second.GetProperty("snapshotStatus").GetString());

        // 3. 新建任务后，POST /api/starmap/overview/refresh 返回 202 并触发后台 Worker 重算
        var addedTask = await CreateTaskAsync(client, projId, "Newly Added Task");
        var refreshRes = await client.PostAsJsonAsync("/api/starmap/overview/refresh", new
        {
            projectId = projId,
            windowDays = 30,
            includeClosed = true
        });
        Assert.Equal(HttpStatusCode.Accepted, refreshRes.StatusCode);
        var refreshBody = await refreshRes.Content.ReadFromJsonAsync<JsonElement>();
        var snapshotId = refreshBody.GetProperty("snapshotId").GetGuid();
        var scopeKey = refreshBody.GetProperty("scopeKey").GetString()!;
        Assert.True(refreshBody.GetProperty("hasPayload").GetBoolean());
        Assert.Contains(refreshBody.GetProperty("status").GetString(), new[] { "Queued", "Running", "Ready" });

        // 轮询等待后台 Worker 将新任务写入持久化快照
        JsonElement updatedGraph = default;
        var foundNewTask = false;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var pollRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true");
            Assert.Equal(HttpStatusCode.OK, pollRes.StatusCode);
            updatedGraph = await pollRes.Content.ReadFromJsonAsync<JsonElement>();
            var ids = updatedGraph.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).ToHashSet();
            if (updatedGraph.GetProperty("snapshotStatus").GetString() == "Ready" && ids.Contains(addedTask.Id))
            {
                foundNewTask = true;
                break;
            }
            await Task.Delay(100);
        }
        Assert.True(foundNewTask, "后台快照 Worker 应在超时前完成刷新并包含新增任务。");
        Assert.True(updatedGraph.GetProperty("isCached").GetBoolean());
        var completedAtAfterFirstRefresh = updatedGraph.GetProperty("snapshotCompletedAt").GetDateTimeOffset();

        // 4. 彻底移除 15s 冷却：Ready 后立刻再新建任务并调用 forceRefresh=true / POST refresh，立即再次生效且不产生重复快照行
        var secondAddedTask = await CreateTaskAsync(client, projId, "Immediate Second Refresh Task");
        var forceRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true&forceRefresh=true");
        Assert.Equal(HttpStatusCode.OK, forceRes.StatusCode);

        // 幂等重复触发不应生成多条快照记录
        var dupRefreshRes = await client.PostAsJsonAsync("/api/starmap/overview/refresh", new
        {
            projectId = projId,
            windowDays = 30,
            includeClosed = true
        });
        Assert.Equal(HttpStatusCode.Accepted, dupRefreshRes.StatusCode);
        var dupBody = await dupRefreshRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(snapshotId, dupBody.GetProperty("snapshotId").GetGuid());

        var foundSecondTask = false;
        var secondDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        DateTimeOffset completedAtAfterSecondRefresh = default;
        while (DateTimeOffset.UtcNow < secondDeadline)
        {
            var pollRes = await client.GetAsync($"/api/starmap?mode=overview&projectId={projId}&windowDays=30&includeClosed=true");
            Assert.Equal(HttpStatusCode.OK, pollRes.StatusCode);
            var body = await pollRes.Content.ReadFromJsonAsync<JsonElement>();
            var ids = body.GetProperty("nodes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).ToHashSet();
            if (body.GetProperty("snapshotStatus").GetString() == "Ready" && ids.Contains(secondAddedTask.Id))
            {
                completedAtAfterSecondRefresh = body.GetProperty("snapshotCompletedAt").GetDateTimeOffset();
                foundSecondTask = true;
                break;
            }
            await Task.Delay(100);
        }
        Assert.True(foundSecondTask, "移除 15s 冷却后，立即再次刷新应在后台完成并包含第二个新增任务。");
        Assert.True(completedAtAfterSecondRefresh >= completedAtAfterFirstRefresh);
        Assert.Equal(1, await CountSnapshotsByScopeKeyAsync(factory, scopeKey));

        // 5. windowDays=0 仅保留未关闭活跃任务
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

    private static async Task<long> CountSnapshotsByScopeKeyAsync(AtlasWebApplicationFactory factory, string scopeKey)
    {
        using var scope = factory.Services.CreateScope();
        var connStr = scope.ServiceProvider.GetRequiredService<IConfiguration>()
            .GetSection("ConnectionStrings:Default").Value!;
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM issues.starmap_snapshots WHERE scope_key = @key";
        cmd.Parameters.AddWithValue("key", scopeKey);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}
