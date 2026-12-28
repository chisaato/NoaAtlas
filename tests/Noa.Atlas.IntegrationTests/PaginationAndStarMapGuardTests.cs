using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class PaginationAndStarMapGuardTests
{
    [Fact]
    public async Task ListTasks_KeysetCursorPagination_CoversAllWithoutDuplicates_ValidatesParams_AndCombinesReadyOnly()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Pagination Project",
            keyPrefix = "PAG"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var created = new List<(Guid Id, string Key, long Number)>();
        for (var i = 1; i <= 7; i++)
        {
            created.Add(await CreateTaskAsync(client, projId, $"Task {i}"));
        }

        // 让第 1 个任务阻塞第 2 个任务，用于验证 readyOnly 与分页组合
        var blockRes = await client.PostAsJsonAsync($"/api/tasks/{created[0].Key}/links", new
        {
            targetIdOrKey = created[1].Key,
            linkTypeKey = "blocks"
        });
        Assert.Equal(HttpStatusCode.OK, blockRes.StatusCode);

        // 1. 非法 limit / cursor / sortBy / sortDir 均返回 400
        var badLimitLow = await client.GetAsync($"/api/tasks?projectId={projId}&limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, badLimitLow.StatusCode);
        Assert.Equal("invalid_limit", (await badLimitLow.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var badLimitHigh = await client.GetAsync($"/api/tasks?projectId={projId}&limit=101");
        Assert.Equal(HttpStatusCode.BadRequest, badLimitHigh.StatusCode);
        Assert.Equal("invalid_limit", (await badLimitHigh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var badCursor = await client.GetAsync($"/api/tasks?projectId={projId}&cursor=not-a-valid-cursor!!!");
        Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
        Assert.Equal("invalid_cursor", (await badCursor.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 合法 Base64Url JSON 但缺少对应排序键（Timestamp / Number）的游标应返回 400
        var missingTimestampCursor = EncodeBase64UrlJson(new
        {
            sortBy = "updatedat",
            sortDir = "desc",
            id = created[0].Id
        });
        var badMissingTs = await client.GetAsync(
            $"/api/tasks?projectId={projId}&sortBy=updatedAt&sortDir=desc&cursor={Uri.EscapeDataString(missingTimestampCursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, badMissingTs.StatusCode);
        Assert.Equal("invalid_cursor", (await badMissingTs.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var missingNumberCursor = EncodeBase64UrlJson(new
        {
            sortBy = "number",
            sortDir = "asc",
            id = created[0].Id
        });
        var badMissingNum = await client.GetAsync(
            $"/api/tasks?projectId={projId}&sortBy=number&sortDir=asc&cursor={Uri.EscapeDataString(missingNumberCursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, badMissingNum.StatusCode);
        Assert.Equal("invalid_cursor", (await badMissingNum.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var badSortBy = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=unknownField");
        Assert.Equal(HttpStatusCode.BadRequest, badSortBy.StatusCode);
        Assert.Equal("invalid_sort_by", (await badSortBy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var badSortDir = await client.GetAsync($"/api/tasks?projectId={projId}&sortDir=sideways");
        Assert.Equal(HttpStatusCode.BadRequest, badSortDir.StatusCode);
        Assert.Equal("invalid_sort_dir", (await badSortDir.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 2. 全量 Keyset 游标翻页（limit=3, sortBy=number, sortDir=asc）：无重复、无遗漏
        var page1Res = await client.GetAsync($"/api/tasks?projectId={projId}&limit=3&sortBy=number&sortDir=asc");
        Assert.Equal(HttpStatusCode.OK, page1Res.StatusCode);
        var page1 = await page1Res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, page1.GetProperty("items").GetArrayLength());
        Assert.True(page1.GetProperty("hasMore").GetBoolean());
        Assert.Equal(7, page1.GetProperty("totalCount").GetInt32());
        var cursor1 = page1.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrWhiteSpace(cursor1));

        // 游标与当前排序方向不匹配应返回 400
        var mismatchedCursorRes = await client.GetAsync(
            $"/api/tasks?projectId={projId}&limit=3&sortBy=number&sortDir=desc&cursor={Uri.EscapeDataString(cursor1!)}");
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedCursorRes.StatusCode);
        Assert.Equal("invalid_cursor", (await mismatchedCursorRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var page2Res = await client.GetAsync(
            $"/api/tasks?projectId={projId}&limit=3&sortBy=number&sortDir=asc&cursor={Uri.EscapeDataString(cursor1!)}");
        Assert.Equal(HttpStatusCode.OK, page2Res.StatusCode);
        var page2 = await page2Res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, page2.GetProperty("items").GetArrayLength());
        Assert.True(page2.GetProperty("hasMore").GetBoolean());
        Assert.True(
            !page2.TryGetProperty("totalCount", out var p2Total) || p2Total.ValueKind == JsonValueKind.Null,
            "翻页默认应跳过 COUNT(*) 返回 null totalCount");
        var cursor2 = page2.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrWhiteSpace(cursor2));

        var page3Res = await client.GetAsync(
            $"/api/tasks?projectId={projId}&limit=3&sortBy=number&sortDir=asc&cursor={Uri.EscapeDataString(cursor2!)}");
        Assert.Equal(HttpStatusCode.OK, page3Res.StatusCode);
        var page3 = await page3Res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, page3.GetProperty("items").GetArrayLength());
        Assert.False(page3.GetProperty("hasMore").GetBoolean());
        Assert.True(
            !page3.TryGetProperty("nextCursor", out var p3Next) || p3Next.ValueKind == JsonValueKind.Null,
            "最后一页 nextCursor 应为 null");

        var collectedIds = page1.GetProperty("items").EnumerateArray()
            .Concat(page2.GetProperty("items").EnumerateArray())
            .Concat(page3.GetProperty("items").EnumerateArray())
            .Select(x => x.GetProperty("id").GetGuid())
            .ToList();
        Assert.Equal(7, collectedIds.Count);
        Assert.Equal(7, collectedIds.Distinct().Count());
        Assert.Equal(created.OrderBy(c => c.Number).Select(c => c.Id).ToList(), collectedIds);

        // 3. readyOnly=true 与分页组合：排除被阻塞的 created[1]，共 6 条
        var readyIds = new List<Guid>();
        string? readyCursor = null;
        int? readyTotal = null;
        var pagesWalked = 0;
        do
        {
            var url = $"/api/tasks?projectId={projId}&readyOnly=true&limit=2&sortBy=number&sortDir=asc";
            if (!string.IsNullOrEmpty(readyCursor))
            {
                url += $"&cursor={Uri.EscapeDataString(readyCursor)}";
            }

            var res = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            if (pagesWalked == 0)
            {
                readyTotal = body.GetProperty("totalCount").GetInt32();
            }

            readyIds.AddRange(body.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));
            var hasMore = body.GetProperty("hasMore").GetBoolean();
            readyCursor = hasMore ? body.GetProperty("nextCursor").GetString() : null;
            pagesWalked++;
            Assert.True(pagesWalked <= 5, "readyOnly 分页不应死循环");
        }
        while (!string.IsNullOrEmpty(readyCursor));

        Assert.Equal(6, readyTotal);
        Assert.Equal(6, readyIds.Count);
        Assert.Equal(6, readyIds.Distinct().Count());
        Assert.DoesNotContain(created[1].Id, readyIds);
        Assert.Contains(created[0].Id, readyIds);
    }

    [Fact]
    public async Task TaskDetail_CapsActivitiesAt30_AndActivitiesEndpointPaginatesRemaining()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Activities Project",
            keyPrefix = "ACT"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var task = await CreateTaskAsync(client, projId, "Busy Activity Task");

        // 创建任务自带 1 条 CREATED 动态，再追加 35 条评论，共 36 条动态
        for (var i = 1; i <= 35; i++)
        {
            var commentRes = await client.PostAsJsonAsync($"/api/tasks/{task.Key}/activities", new
            {
                contentMd = $"Comment #{i}"
            });
            Assert.Equal(HttpStatusCode.OK, commentRes.StatusCode);
        }

        // 1. GET /api/tasks/{idOrKey} 默认返回最新 30 条动态并附带续翻游标
        var detailRes = await client.GetAsync($"/api/tasks/{task.Key}");
        Assert.Equal(HttpStatusCode.OK, detailRes.StatusCode);
        var detail = await detailRes.Content.ReadFromJsonAsync<JsonElement>();

        var firstBatch = detail.GetProperty("activities").EnumerateArray().ToList();
        Assert.Equal(30, firstBatch.Count);
        Assert.True(detail.GetProperty("activitiesHasMore").GetBoolean());
        var nextCursor = detail.GetProperty("activitiesNextCursor").GetString();
        Assert.False(string.IsNullOrWhiteSpace(nextCursor));

        // 2. 通过 GET /api/tasks/{idOrKey}/activities 续翻剩余 6 条
        var page2Res = await client.GetAsync(
            $"/api/tasks/{task.Key}/activities?cursor={Uri.EscapeDataString(nextCursor!)}&limit=30");
        Assert.Equal(HttpStatusCode.OK, page2Res.StatusCode);
        var page2 = await page2Res.Content.ReadFromJsonAsync<JsonElement>();

        var secondBatch = page2.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(6, secondBatch.Count);
        Assert.False(page2.GetProperty("hasMore").GetBoolean());
        Assert.True(
            !page2.TryGetProperty("nextCursor", out var nextAfterLast) || nextAfterLast.ValueKind == JsonValueKind.Null,
            "动态流末页 nextCursor 应为 null");

        var allActivityIds = firstBatch
            .Concat(secondBatch)
            .Select(a => a.GetProperty("id").GetGuid())
            .ToList();
        Assert.Equal(36, allActivityIds.Count);
        Assert.Equal(36, allActivityIds.Distinct().Count());
        Assert.Contains(secondBatch, a => a.GetProperty("action").GetString() == "CREATED");

        // 3. 非法 limit 与非法 cursor 返回 400
        var badLimit = await client.GetAsync($"/api/tasks/{task.Key}/activities?limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, badLimit.StatusCode);
        Assert.Equal("invalid_limit", (await badLimit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var badCursor = await client.GetAsync($"/api/tasks/{task.Key}/activities?cursor=invalid-cursor");
        Assert.Equal(HttpStatusCode.BadRequest, badCursor.StatusCode);
        Assert.Equal("invalid_cursor", (await badCursor.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task StarMap_EnforcesIncludeClosed_MaxNodesTruncation_AndMaxDepthFocus()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "StarMap Guard Project",
            keyPrefix = "STM"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 创建 5 个活跃链式节点 N0 -> N1 -> N2 -> N3 -> N4
        var chain = new List<(Guid Id, string Key, long Number)>();
        for (var i = 0; i < 5; i++)
        {
            chain.Add(await CreateTaskAsync(client, projId, $"Chain Node {i}"));
        }

        for (var i = 0; i < chain.Count - 1; i++)
        {
            var linkRes = await client.PostAsJsonAsync($"/api/tasks/{chain[i].Key}/links", new
            {
                targetIdOrKey = chain[i + 1].Key,
                linkTypeKey = "precedes"
            });
            Assert.Equal(HttpStatusCode.OK, linkRes.StatusCode);
        }

        // 再创建 2 个已关闭任务
        var closed1 = await CreateTaskAsync(client, projId, "Closed Node 1", initialCategory: "Closed");
        var closed2 = await CreateTaskAsync(client, projId, "Closed Node 2", initialCategory: "Closed");

        // 1. 默认 includeClosed=false：省略 2 个已关闭节点并上报 omittedClosedCount=2
        var defaultRes = await client.GetAsync($"/api/starmap?projectId={projId}");
        Assert.Equal(HttpStatusCode.OK, defaultRes.StatusCode);
        var defaultGraph = await defaultRes.Content.ReadFromJsonAsync<JsonElement>();
        var defaultNodeIds = defaultGraph.GetProperty("nodes").EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid())
            .ToHashSet();
        Assert.Equal(5, defaultNodeIds.Count);
        Assert.DoesNotContain(closed1.Id, defaultNodeIds);
        Assert.DoesNotContain(closed2.Id, defaultNodeIds);
        Assert.Equal(7, defaultGraph.GetProperty("totalNodeCount").GetInt32());
        Assert.Equal(2, defaultGraph.GetProperty("omittedClosedCount").GetInt32());
        Assert.False(defaultGraph.GetProperty("truncated").GetBoolean());
        Assert.Equal(150, defaultGraph.GetProperty("appliedMaxNodes").GetInt32());

        // 2. includeClosed=true：包含全部 7 个节点，omittedClosedCount=0
        var withClosedRes = await client.GetAsync($"/api/starmap?projectId={projId}&includeClosed=true");
        Assert.Equal(HttpStatusCode.OK, withClosedRes.StatusCode);
        var withClosedGraph = await withClosedRes.Content.ReadFromJsonAsync<JsonElement>();
        var withClosedIds = withClosedGraph.GetProperty("nodes").EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid())
            .ToHashSet();
        Assert.Equal(7, withClosedIds.Count);
        Assert.Contains(closed1.Id, withClosedIds);
        Assert.Contains(closed2.Id, withClosedIds);
        Assert.Equal(7, withClosedGraph.GetProperty("totalNodeCount").GetInt32());
        Assert.Equal(0, withClosedGraph.GetProperty("omittedClosedCount").GetInt32());
        Assert.False(withClosedGraph.GetProperty("truncated").GetBoolean());

        // 3. maxNodes 截断保护：maxNodes=3 截断活跃节点并标记 truncated=true
        var truncatedRes = await client.GetAsync($"/api/starmap?projectId={projId}&maxNodes=3");
        Assert.Equal(HttpStatusCode.OK, truncatedRes.StatusCode);
        var truncatedGraph = await truncatedRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, truncatedGraph.GetProperty("nodes").GetArrayLength());
        Assert.True(truncatedGraph.GetProperty("truncated").GetBoolean());
        Assert.Equal(3, truncatedGraph.GetProperty("appliedMaxNodes").GetInt32());
        Assert.Equal(2, truncatedGraph.GetProperty("omittedClosedCount").GetInt32());
        Assert.Equal(7, truncatedGraph.GetProperty("totalNodeCount").GetInt32());

        // 4. rootTask + maxDepth 聚焦跳数限制
        var depth2Res = await client.GetAsync($"/api/starmap?rootTask={chain[0].Key}&maxDepth=2");
        Assert.Equal(HttpStatusCode.OK, depth2Res.StatusCode);
        var depth2Graph = await depth2Res.Content.ReadFromJsonAsync<JsonElement>();
        var depth2Ids = depth2Graph.GetProperty("nodes").EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid())
            .ToHashSet();
        Assert.Equal(3, depth2Ids.Count);
        Assert.Contains(chain[0].Id, depth2Ids);
        Assert.Contains(chain[1].Id, depth2Ids);
        Assert.Contains(chain[2].Id, depth2Ids);
        Assert.DoesNotContain(chain[3].Id, depth2Ids);
        Assert.DoesNotContain(chain[4].Id, depth2Ids);

        var depth4Res = await client.GetAsync($"/api/starmap?rootTask={chain[0].Key}&maxDepth=4");
        Assert.Equal(HttpStatusCode.OK, depth4Res.StatusCode);
        var depth4Graph = await depth4Res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5, depth4Graph.GetProperty("nodes").GetArrayLength());

        // 5. rootTask 为子任务时，向上父任务 BFS 必须保留父节点
        var parentNode = await CreateTaskAsync(client, projId, "StarMap Parent");
        var childNodeRes = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "StarMap Child",
            parentTaskId = parentNode.Id
        });
        Assert.Equal(HttpStatusCode.OK, childNodeRes.StatusCode);
        var childNodeKey = (await childNodeRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        var childRootRes = await client.GetAsync($"/api/starmap?rootTask={childNodeKey}&maxDepth=1");
        Assert.Equal(HttpStatusCode.OK, childRootRes.StatusCode);
        var childRootIds = (await childRootRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("nodes")
            .EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid())
            .ToHashSet();
        Assert.Contains(parentNode.Id, childRootIds);

        // 4.5 截断优先级：rootTask 与其直连依赖（Open）优先于非直连的 Active 节点被保留
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{chain[3].Key}", new { targetCategory = "Active" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{chain[4].Key}", new { targetCategory = "Active" })).StatusCode);
        var focusedTruncRes = await client.GetAsync($"/api/starmap?rootTask={chain[0].Key}&maxDepth=4&maxNodes=2");
        Assert.Equal(HttpStatusCode.OK, focusedTruncRes.StatusCode);
        var focusedTruncGraph = await focusedTruncRes.Content.ReadFromJsonAsync<JsonElement>();
        var focusedTruncIds = focusedTruncGraph.GetProperty("nodes").EnumerateArray()
            .Select(n => n.GetProperty("id").GetGuid())
            .ToHashSet();
        Assert.True(focusedTruncGraph.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, focusedTruncIds.Count);
        Assert.Contains(chain[0].Id, focusedTruncIds);
        Assert.Contains(chain[1].Id, focusedTruncIds);

        // 5. 非法 maxNodes / maxDepth 返回 400
        var badMaxNodes = await client.GetAsync($"/api/starmap?projectId={projId}&maxNodes=301");
        Assert.Equal(HttpStatusCode.BadRequest, badMaxNodes.StatusCode);
        Assert.Equal("invalid_max_nodes", (await badMaxNodes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var badMaxDepth = await client.GetAsync($"/api/starmap?rootTask={chain[0].Key}&maxDepth=7");
        Assert.Equal(HttpStatusCode.BadRequest, badMaxDepth.StatusCode);
        Assert.Equal("invalid_max_depth", (await badMaxDepth.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task TasksList_DeferredJoinPagePagination_CoversPagesOutOfRangeAndValidation()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await client.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Deferred Join Page Project",
            keyPrefix = "DJP"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 创建 7 个任务，按 number desc 以 limit=3 分成 3 页（3, 3, 1）
        var createdNumbers = new List<long>();
        for (var i = 1; i <= 7; i++)
        {
            var t = await CreateTaskAsync(client, projId, $"Page Task {i}");
            createdNumbers.Add(t.Number);
        }

        var expectedOrder = createdNumbers.OrderByDescending(n => n).ToList();
        var collected = new List<long>();

        for (var pageNum = 1; pageNum <= 3; pageNum++)
        {
            var res = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=number&sortDir=desc&limit=3&page={pageNum}");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal(7, body.GetProperty("totalCount").GetInt32());
            Assert.Equal(pageNum, body.GetProperty("page").GetInt32());
            Assert.Equal(3, body.GetProperty("pageSize").GetInt32());
            Assert.Equal(3, body.GetProperty("totalPages").GetInt32());
            Assert.Equal(pageNum < 3, body.GetProperty("hasMore").GetBoolean());
            Assert.True(
                !body.TryGetProperty("nextCursor", out var nextCur) || nextCur.ValueKind == JsonValueKind.Null,
                "page 模式下 nextCursor 应为 null");

            var pageNumbers = body.GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("number").GetInt64())
                .ToList();
            Assert.Equal(pageNum < 3 ? 3 : 1, pageNumbers.Count);
            collected.AddRange(pageNumbers);
        }

        Assert.Equal(expectedOrder, collected);

        // 超出 totalPages 返回空列表但携带正确的 totalCount / totalPages
        var outOfRangeRes = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=number&sortDir=desc&limit=3&page=4");
        Assert.Equal(HttpStatusCode.OK, outOfRangeRes.StatusCode);
        var outOfRange = await outOfRangeRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, outOfRange.GetProperty("items").GetArrayLength());
        Assert.Equal(7, outOfRange.GetProperty("totalCount").GetInt32());
        Assert.Equal(4, outOfRange.GetProperty("page").GetInt32());
        Assert.Equal(3, outOfRange.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, outOfRange.GetProperty("totalPages").GetInt32());
        Assert.False(outOfRange.GetProperty("hasMore").GetBoolean());

        // 超大 page 不发生 32 位偏移溢出，安全早退返回空页
        var hugePageRes = await client.GetAsync($"/api/tasks?projectId={projId}&limit=3&page={int.MaxValue}");
        Assert.Equal(HttpStatusCode.OK, hugePageRes.StatusCode);
        var hugePage = await hugePageRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, hugePage.GetProperty("items").GetArrayLength());
        Assert.Equal(7, hugePage.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, hugePage.GetProperty("totalPages").GetInt32());
        Assert.False(hugePage.GetProperty("hasMore").GetBoolean());

        // sortBy=priority 与 sortBy=displayKey 在 page 与 cursor 模式下均正常排序且翻页无重复无遗漏
        var prioPage1 = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=priority&sortDir=desc&limit=4&page=1");
        Assert.Equal(HttpStatusCode.OK, prioPage1.StatusCode);
        var prioCursorPage1Res = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=priority&sortDir=desc&limit=4");
        Assert.Equal(HttpStatusCode.OK, prioCursorPage1Res.StatusCode);
        var prioCursorPage1 = await prioCursorPage1Res.Content.ReadFromJsonAsync<JsonElement>();
        var prioCursor = prioCursorPage1.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrWhiteSpace(prioCursor));
        var prioCursorPage2Res = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=priority&sortDir=desc&limit=4&cursor={Uri.EscapeDataString(prioCursor!)}");
        Assert.Equal(HttpStatusCode.OK, prioCursorPage2Res.StatusCode);
        var prioAllIds = prioCursorPage1.GetProperty("items").EnumerateArray()
            .Concat((await prioCursorPage2Res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray())
            .Select(x => x.GetProperty("id").GetGuid())
            .ToList();
        Assert.Equal(7, prioAllIds.Count);
        Assert.Equal(7, prioAllIds.Distinct().Count());

        var dkCursorPage1Res = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=displayKey&sortDir=asc&limit=4");
        Assert.Equal(HttpStatusCode.OK, dkCursorPage1Res.StatusCode);
        var dkCursorPage1 = await dkCursorPage1Res.Content.ReadFromJsonAsync<JsonElement>();
        var dkCursor = dkCursorPage1.GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrWhiteSpace(dkCursor));
        var dkCursorPage2Res = await client.GetAsync($"/api/tasks?projectId={projId}&sortBy=displayKey&sortDir=asc&limit=4&cursor={Uri.EscapeDataString(dkCursor!)}");
        Assert.Equal(HttpStatusCode.OK, dkCursorPage2Res.StatusCode);
        var dkAllKeys = dkCursorPage1.GetProperty("items").EnumerateArray()
            .Concat((await dkCursorPage2Res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray())
            .Select(x => x.GetProperty("displayKey").GetString()!)
            .ToList();
        Assert.Equal(7, dkAllKeys.Count);
        Assert.Equal(7, dkAllKeys.Distinct().Count());

        // page < 1 返回 400 invalid_page
        var invalidPageRes = await client.GetAsync($"/api/tasks?projectId={projId}&page=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPageRes.StatusCode);
        Assert.Equal("invalid_page", (await invalidPageRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // page 与 cursor 同时传入返回 400 invalid_pagination_mode
        var conflictModeRes = await client.GetAsync($"/api/tasks?projectId={projId}&page=1&cursor=abc");
        Assert.Equal(HttpStatusCode.BadRequest, conflictModeRes.StatusCode);
        Assert.Equal("invalid_pagination_mode", (await conflictModeRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private static async Task<(Guid Id, string Key, long Number)> CreateTaskAsync(
        HttpClient client,
        Guid projectId,
        string title,
        string? initialCategory = null)
    {
        var res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId,
            title,
            priority = "Medium",
            initialCategory
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (
            json.GetProperty("id").GetGuid(),
            json.GetProperty("displayKey").GetString()!,
            json.GetProperty("number").GetInt64());
    }

    private static string EncodeBase64UrlJson(object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
