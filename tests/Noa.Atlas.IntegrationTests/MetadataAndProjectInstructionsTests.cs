using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class MetadataAndProjectInstructionsTests
{
    [Fact]
    public async Task TaskAndActivityMetadata_SupportsNamespacesMerge_CoAuthorProjection_AndGinIndexes()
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
            name = "Metadata Project",
            keyPrefix = "META"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. 携带 X-Atlas-Co-Author 与自定义 syncFrom / originRepo 命名空间创建任务
        using var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
        {
            Content = JsonContent.Create(new
            {
                projectId = projId,
                title = "带结构化 Metadata 的同步任务",
                metadata = new Dictionary<string, object?>
                {
                    ["syncFrom"] = new { provider = "github", repo = "acme/atlas", number = 42 },
                    ["originRepo"] = "acme/atlas"
                }
            })
        };
        createReq.Headers.Add("X-Atlas-Co-Author", "Antigravity");
        var createRes = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);
        var created = await createRes.Content.ReadFromJsonAsync<JsonElement>();
        var taskId = created.GetProperty("id").GetGuid();

        // 任务本身同时拥有 coAuthor（由 Header 自动注入）与 syncFrom / originRepo
        var createdMeta = created.GetProperty("metadata");
        Assert.Equal("Agent", createdMeta.GetProperty("coAuthor").GetProperty("type").GetString());
        Assert.Equal("Antigravity", createdMeta.GetProperty("coAuthor").GetProperty("name").GetString());
        Assert.Equal("github", createdMeta.GetProperty("syncFrom").GetProperty("provider").GetString());
        Assert.Equal(42, createdMeta.GetProperty("syncFrom").GetProperty("number").GetInt32());
        Assert.Equal("acme/atlas", createdMeta.GetProperty("originRepo").GetString());

        // CREATED 活动同时包含 metadata.coAuthor 与向后兼容投影 coAuthorType/coAuthorName
        var createdAct = created.GetProperty("activities").EnumerateArray()
            .Single(a => a.GetProperty("action").GetString() == "CREATED");
        Assert.Equal("Agent", createdAct.GetProperty("coAuthorType").GetString());
        Assert.Equal("Antigravity", createdAct.GetProperty("coAuthorName").GetString());
        Assert.Equal("Antigravity", createdAct.GetProperty("metadata").GetProperty("coAuthor").GetProperty("name").GetString());

        // 2. PATCH 增量合并 syncOut 命名空间，不得覆盖已有 coAuthor / syncFrom / originRepo
        var patchRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            metadata = new Dictionary<string, object?>
            {
                ["syncOut"] = new { pr = 108, status = "linked" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);
        var patched = await patchRes.Content.ReadFromJsonAsync<JsonElement>();
        var patchedMeta = patched.GetProperty("metadata");
        Assert.Equal("Antigravity", patchedMeta.GetProperty("coAuthor").GetProperty("name").GetString());
        Assert.Equal("github", patchedMeta.GetProperty("syncFrom").GetProperty("provider").GetString());
        Assert.Equal("acme/atlas", patchedMeta.GetProperty("originRepo").GetString());
        Assert.Equal(108, patchedMeta.GetProperty("syncOut").GetProperty("pr").GetInt32());

        // 3. PATCH 传 null 删除普通命名空间 originRepo，同时保护 coAuthor 不被 null 抹除
        var removeRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            metadata = new Dictionary<string, object?>
            {
                ["originRepo"] = null,
                ["coAuthor"] = null
            }
        });
        Assert.Equal(HttpStatusCode.OK, removeRes.StatusCode);
        var afterRemoveMeta = (await removeRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("metadata");
        Assert.False(afterRemoveMeta.TryGetProperty("originRepo", out _));
        Assert.Equal("Antigravity", afterRemoveMeta.GetProperty("coAuthor").GetProperty("name").GetString());
        Assert.Equal(108, afterRemoveMeta.GetProperty("syncOut").GetProperty("pr").GetInt32());

        // 4. 列表接口返回 metadata
        var listRes = await client.GetAsync($"/api/tasks?projectId={projId}");
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var listItems = (await listRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items");
        var listedTask = listItems.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == taskId);
        Assert.Equal("github", listedTask.GetProperty("metadata").GetProperty("syncFrom").GetProperty("provider").GetString());

        // 5. 评论支持 metadata 与 X-Atlas-Co-Author 共存
        using var commentReq = new HttpRequestMessage(HttpMethod.Post, $"/api/tasks/{taskId}/activities")
        {
            Content = JsonContent.Create(new
            {
                contentMd = "外部 PR 同步评论",
                metadata = new Dictionary<string, object?>
                {
                    ["syncFrom"] = new { commentId = "gh-c-99" }
                }
            })
        };
        commentReq.Headers.Add("X-Atlas-Co-Author", "GitSyncBot");
        var commentRes = await client.SendAsync(commentReq);
        Assert.Equal(HttpStatusCode.OK, commentRes.StatusCode);
        var commentJson = await commentRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Agent", commentJson.GetProperty("coAuthorType").GetString());
        Assert.Equal("GitSyncBot", commentJson.GetProperty("coAuthorName").GetString());
        Assert.Equal("gh-c-99", commentJson.GetProperty("metadata").GetProperty("syncFrom").GetProperty("commentId").GetString());

        // 6. 超大 metadata 被拒绝（400）
        var oversizedRes = await client.PatchAsJsonAsync($"/api/tasks/{taskId}", new
        {
            metadata = new Dictionary<string, object?>
            {
                ["blob"] = new string('x', 40_000)
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, oversizedRes.StatusCode);

        // 7. 验证数据库 schema：tasks/task_activities 已具备 jsonb metadata + GIN 索引，且冗余 co_author_* 列已清理
        await using var conn = new NpgsqlConnection(fixture.Database.ConnectionString);
        await conn.OpenAsync();

        await using (var idxCmd = new NpgsqlCommand(
            """
            SELECT COUNT(*)::int
            FROM pg_indexes
            WHERE schemaname = 'issues'
              AND indexname IN ('ix_tasks_metadata_gin', 'ix_task_activities_metadata_gin')
            """,
            conn))
        {
            var ginIndexCount = Convert.ToInt32(await idxCmd.ExecuteScalarAsync());
            Assert.Equal(2, ginIndexCount);
        }

        await using (var colCmd = new NpgsqlCommand(
            """
            SELECT COUNT(*)::int
            FROM information_schema.columns
            WHERE table_schema = 'issues'
              AND table_name = 'task_activities'
              AND column_name IN ('co_author_type', 'co_author_name')
            """,
            conn))
        {
            var legacyCoAuthorColCount = Convert.ToInt32(await colCmd.ExecuteScalarAsync());
            Assert.Equal(0, legacyCoAuthorColCount);
        }
    }

    [Fact]
    public async Task ProjectAgentInstructions_SupportsCrudAndLTreeAncestorInheritance()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        // 1. 创建根项目（带指令）
        var rootRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Root Platform",
            keyPrefix = "ROOT",
            agentInstructions = "  1. 所有变更必须附带单元测试。  "
        });
        Assert.Equal(HttpStatusCode.Created, rootRes.StatusCode);
        var rootJson = await rootRes.Content.ReadFromJsonAsync<JsonElement>();
        var rootId = rootJson.GetProperty("id").GetGuid();
        Assert.Equal("1. 所有变更必须附带单元测试。", rootJson.GetProperty("agentInstructions").GetString());
        Assert.Equal("1. 所有变更必须附带单元测试。", rootJson.GetProperty("effectiveAgentInstructions").GetString());

        // 2. 创建中间子项目（不设指令，应继承根项目）
        var midRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Backend Services",
            parentId = rootId
        });
        Assert.Equal(HttpStatusCode.Created, midRes.StatusCode);
        var midJson = await midRes.Content.ReadFromJsonAsync<JsonElement>();
        var midId = midJson.GetProperty("id").GetGuid();
        Assert.Equal(JsonValueKind.Null, midJson.GetProperty("agentInstructions").ValueKind);
        Assert.Equal("1. 所有变更必须附带单元测试。", midJson.GetProperty("effectiveAgentInstructions").GetString());

        // 3. 创建叶子孙项目（带自有指令，应自顶向下拼接）
        var leafRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Billing API",
            parentId = midId,
            agentInstructions = "3. 金额统一使用整数分。"
        });
        Assert.Equal(HttpStatusCode.Created, leafRes.StatusCode);
        var leafJson = await leafRes.Content.ReadFromJsonAsync<JsonElement>();
        var leafId = leafJson.GetProperty("id").GetGuid();
        Assert.Equal("3. 金额统一使用整数分。", leafJson.GetProperty("agentInstructions").GetString());
        Assert.Equal(
            "1. 所有变更必须附带单元测试。\n\n3. 金额统一使用整数分。",
            leafJson.GetProperty("effectiveAgentInstructions").GetString());

        // 4. 更新中间子项目补充指令，验证 GET /api/projects 按深度升序拼接三层
        var patchMidRes = await client.PatchAsJsonAsync($"/api/projects/{midId}", new
        {
            agentInstructions = "2. 严禁跨文件 partial class。"
        });
        Assert.Equal(HttpStatusCode.OK, patchMidRes.StatusCode);

        var listProjects = await (await client.GetAsync("/api/projects")).Content.ReadFromJsonAsync<JsonElement>();
        var leafFromList = listProjects.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == leafId);
        Assert.Equal(
            "1. 所有变更必须附带单元测试。\n\n2. 严禁跨文件 partial class。\n\n3. 金额统一使用整数分。",
            leafFromList.GetProperty("effectiveAgentInstructions").GetString());

        // 5. 清空中间子项目指令（clearAgentInstructions = true）
        var clearMidRes = await client.PatchAsJsonAsync($"/api/projects/{midId}", new
        {
            clearAgentInstructions = true
        });
        Assert.Equal(HttpStatusCode.OK, clearMidRes.StatusCode);
        var clearedMid = await clearMidRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, clearedMid.GetProperty("agentInstructions").ValueKind);
        Assert.Equal("1. 所有变更必须附带单元测试。", clearedMid.GetProperty("effectiveAgentInstructions").GetString());

        var listAfterClear = await (await client.GetAsync("/api/projects")).Content.ReadFromJsonAsync<JsonElement>();
        var leafAfterClear = listAfterClear.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == leafId);
        Assert.Equal(
            "1. 所有变更必须附带单元测试。\n\n3. 金额统一使用整数分。",
            leafAfterClear.GetProperty("effectiveAgentInstructions").GetString());

        // 6. 链上全为空的项目返回 null
        var emptyProjRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "No Instructions Project"
        });
        Assert.Equal(HttpStatusCode.Created, emptyProjRes.StatusCode);
        var emptyProjJson = await emptyProjRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, emptyProjJson.GetProperty("agentInstructions").ValueKind);
        Assert.Equal(JsonValueKind.Null, emptyProjJson.GetProperty("effectiveAgentInstructions").ValueKind);

        // 7. 超过 16000 字符上限返回 400
        var tooLongRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Too Long Instructions",
            agentInstructions = new string('a', 16001)
        });
        Assert.Equal(HttpStatusCode.BadRequest, tooLongRes.StatusCode);
        var tooLongBody = await tooLongRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_agent_instructions", tooLongBody.GetProperty("code").GetString());
    }

    [Fact]
    public async Task CreateProject_RejectsNonExistentOrCrossWorkspaceWorkflowId()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        // 1. 不存在的 workflowId 应返回 400 workflow_not_found
        var missingWfRes = await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Bad Workflow Project",
            workflowId = Guid.CreateVersion7()
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingWfRes.StatusCode);
        var missingWfBody = await missingWfRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("workflow_not_found", missingWfBody.GetProperty("code").GetString());

        // 2. 创建第二个 Workspace 并在其中克隆一个专属工作流
        var ws2Res = await client.PostAsJsonAsync("/api/workspaces", new
        {
            name = "Second Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, ws2Res.StatusCode);
        var ws2Id = (await ws2Res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var ws1Workspaces = await (await client.GetAsync("/api/workspaces")).Content.ReadFromJsonAsync<JsonElement>();
        var ws1Id = ws1Workspaces.EnumerateArray().First(w => w.GetProperty("id").GetGuid() != ws2Id).GetProperty("id").GetGuid();

        var systemWorkflows = await (await client.GetAsync("/api/workflows")).Content.ReadFromJsonAsync<JsonElement>();
        var systemWfId = systemWorkflows.EnumerateArray().First().GetProperty("id").GetGuid();

        using var cloneReq = new HttpRequestMessage(HttpMethod.Post, $"/api/workflows/{systemWfId}/clone")
        {
            Content = JsonContent.Create(new { name = "WS2 Exclusive Workflow" })
        };
        cloneReq.Headers.Add("X-Workspace-Id", ws2Id.ToString());
        var cloneRes = await client.SendAsync(cloneReq);
        Assert.Equal(HttpStatusCode.Created, cloneRes.StatusCode);
        var ws2WorkflowId = (await cloneRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 3. 在 WS1 中尝试引用 WS2 的专属 workflowId -> 应被拒绝（400 workflow_not_found）
        using var crossWsCreateReq = new HttpRequestMessage(HttpMethod.Post, "/api/projects")
        {
            Content = JsonContent.Create(new
            {
                name = "Cross WS Workflow Project",
                workflowId = ws2WorkflowId
            })
        };
        crossWsCreateReq.Headers.Add("X-Workspace-Id", ws1Id.ToString());
        var crossWsCreateRes = await client.SendAsync(crossWsCreateReq);
        Assert.Equal(HttpStatusCode.BadRequest, crossWsCreateRes.StatusCode);
        var crossWsBody = await crossWsCreateRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("workflow_not_found", crossWsBody.GetProperty("code").GetString());

        // 4. 在 WS2 中引用自己的 workflowId -> 成功创建（201）
        using var sameWsCreateReq = new HttpRequestMessage(HttpMethod.Post, "/api/projects")
        {
            Content = JsonContent.Create(new
            {
                name = "Same WS Workflow Project",
                workflowId = ws2WorkflowId
            })
        };
        sameWsCreateReq.Headers.Add("X-Workspace-Id", ws2Id.ToString());
        var sameWsCreateRes = await client.SendAsync(sameWsCreateReq);
        Assert.Equal(HttpStatusCode.Created, sameWsCreateRes.StatusCode);
    }
}
