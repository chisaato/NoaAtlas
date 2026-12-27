using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class IdempotencyAndConflictTests
{
    [Fact]
    public async Task CreateTask_And_AddComment_Support_IdempotencyKey_Replay_And_Reuse_Rejection()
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
            name = "Idempotency Project",
            keyPrefix = "IDM"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 同 Idempotency-Key + 同请求体创建任务，返回相同实体且数据库仅有一条
        const string createKey = "idem-create-task-001";
        var createPayload = new { projectId = projId, title = "Offline Task", priority = "High" };

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
        {
            Content = JsonContent.Create(createPayload)
        };
        req1.Headers.Add("Idempotency-Key", createKey);
        var res1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.OK, res1.StatusCode);
        var task1 = await res1.Content.ReadFromJsonAsync<JsonElement>();
        var taskId = task1.GetProperty("id").GetGuid();

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
        {
            Content = JsonContent.Create(createPayload)
        };
        req2.Headers.Add("Idempotency-Key", createKey);
        var res2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);
        var task2 = await res2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(taskId, task2.GetProperty("id").GetGuid());

        var list = await (await client.GetAsync($"/api/tasks?projectId={projId}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, list.GetProperty("items").GetArrayLength());

        // 2. 同 Idempotency-Key + 不同请求体返回 409 idempotency_key_reused
        using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
        {
            Content = JsonContent.Create(new { projectId = projId, title = "Different Title", priority = "High" })
        };
        req3.Headers.Add("Idempotency-Key", createKey);
        var res3 = await client.SendAsync(req3);
        Assert.Equal(HttpStatusCode.Conflict, res3.StatusCode);
        var reuseErr = await res3.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("idempotency_key_reused", reuseErr.GetProperty("code").GetString());

        // 3. 同 Idempotency-Key 重复发表评论仅入库一条
        const string commentKey = "idem-comment-001";
        var commentPayload = new { contentMd = "离线同步评论" };

        using var cReq1 = new HttpRequestMessage(HttpMethod.Post, $"/api/tasks/{taskId}/activities")
        {
            Content = JsonContent.Create(commentPayload)
        };
        cReq1.Headers.Add("Idempotency-Key", commentKey);
        var cRes1 = await client.SendAsync(cReq1);
        Assert.Equal(HttpStatusCode.OK, cRes1.StatusCode);
        var c1 = await cRes1.Content.ReadFromJsonAsync<JsonElement>();

        using var cReq2 = new HttpRequestMessage(HttpMethod.Post, $"/api/tasks/{taskId}/activities")
        {
            Content = JsonContent.Create(commentPayload)
        };
        cReq2.Headers.Add("Idempotency-Key", commentKey);
        var cRes2 = await client.SendAsync(cReq2);
        Assert.Equal(HttpStatusCode.OK, cRes2.StatusCode);
        var c2 = await cRes2.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(c1.GetProperty("id").GetGuid(), c2.GetProperty("id").GetGuid());

        var detail = await (await client.GetAsync($"/api/tasks/{taskId}")).Content.ReadFromJsonAsync<JsonElement>();
        var commentCount = detail.GetProperty("activities").EnumerateArray()
            .Count(a => a.GetProperty("action").GetString() == "COMMENTED");
        Assert.Equal(1, commentCount);
    }

    [Fact]
    public async Task UpdateTask_Detects_ContentConflict_Only_For_Title_Or_Description_With_ExpectedUpdatedAt()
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
            name = "Conflict Project",
            keyPrefix = "CNF"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var createdRes = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "Initial Title",
            descriptionMd = "Initial Body"
        });
        Assert.Equal(HttpStatusCode.OK, createdRes.StatusCode);
        var created = await createdRes.Content.ReadFromJsonAsync<JsonElement>();
        var taskId = created.GetProperty("id").GetGuid();
        var staleUpdatedAt = created.GetProperty("updatedAt").GetDateTimeOffset();

        await Task.Delay(25);

        // 先由另一端更新标题与正文
        var remotePatch = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            title = "Remote Title",
            descriptionMd = "Remote Body"
        });
        Assert.Equal(HttpStatusCode.OK, remotePatch.StatusCode);
        var remote = await remotePatch.Content.ReadFromJsonAsync<JsonElement>();
        var remoteUpdatedAt = remote.GetProperty("updatedAt").GetDateTimeOffset();
        Assert.True(remoteUpdatedAt > staleUpdatedAt);

        // 1. 携带过期 ExpectedUpdatedAt 修改标量字段（优先级）应继续字段级合并
        var scalarRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            priority = "Urgent",
            expectedUpdatedAt = staleUpdatedAt
        });
        Assert.Equal(HttpStatusCode.OK, scalarRes.StatusCode);

        // 2. 携带过期 ExpectedUpdatedAt 修改标题/正文返回 409 task_content_conflict 与服务端快照
        var conflictRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            title = "Offline Conflicting Title",
            expectedUpdatedAt = staleUpdatedAt
        });
        Assert.Equal(HttpStatusCode.Conflict, conflictRes.StatusCode);
        var conflict = await conflictRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("task_content_conflict", conflict.GetProperty("code").GetString());
        Assert.Equal("Remote Title", conflict.GetProperty("serverTitle").GetString());
        Assert.Equal("Remote Body", conflict.GetProperty("serverDescriptionMd").GetString());
        Assert.Equal("Remote Title", conflict.GetProperty("task").GetProperty("title").GetString());

        // 3. 不传 ExpectedUpdatedAt（强推覆盖或旧客户端）保持向后兼容直接成功
        var forceRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            title = "Forced Title"
        });
        Assert.Equal(HttpStatusCode.OK, forceRes.StatusCode);
        var forced = await forceRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Forced Title", forced.GetProperty("title").GetString());
    }

    [Fact]
    public async Task CreateTask_WithConcurrentSameIdempotencyKey_CreatesOnlyOnceWithout500()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var projRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Concurrent Idem Project",
            keyPrefix = "CIDEM" + Random.Shared.Next(100, 999)
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var idemKey = $"concurrent-task-{Guid.NewGuid():N}";
        var payload = new { projectId = projId, title = "Concurrent Idempotent Task" };

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Add("Idempotency-Key", idemKey);
            return client.SendAsync(req);
        }));

        var ids = new HashSet<Guid>();
        foreach (var res in responses)
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            ids.Add(body.GetProperty("id").GetGuid());
        }

        Assert.Single(ids);
    }

    [Fact]
    public async Task WorkspaceMemberIndexes_KeepBothPrincipalLookupAndDefaultPartialUnique()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();
        // 触发应用启动与迁移执行
        var client = factory.CreateApiClient();
        _ = await client.GetAsync("/api/meta");

        await using var conn = new NpgsqlConnection(fixture.Database.ConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT indexname
            FROM pg_indexes
            WHERE schemaname = 'issues'
              AND tablename = 'workspace_members'
            """;
        var indexes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            indexes.Add(reader.GetString(0));
        }

        Assert.Contains("ix_workspace_members_principal_id", indexes);
        Assert.Contains("ix_workspace_members_principal_default", indexes);
    }
}
