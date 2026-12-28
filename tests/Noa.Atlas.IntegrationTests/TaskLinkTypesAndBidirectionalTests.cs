using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class TaskLinkTypesAndBidirectionalTests
{
    [Fact]
    public async Task LinkTypes_AndBidirectionalLinks_WorkEndToEnd_WithAcyclicityAndBlockerSemantics()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        // 1. 默认种子包含 4 个系统关联类型（blocks, precedes, relates_to, duplicates）
        var listRes = await adminClient.GetAsync("/api/link-types");
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var defaultTypes = await listRes.Content.ReadFromJsonAsync<JsonElement>();
        var keys = defaultTypes.EnumerateArray().Select(x => x.GetProperty("key").GetString()).ToList();
        Assert.Contains("blocks", keys);
        Assert.Contains("precedes", keys);
        Assert.Contains("relates_to", keys);
        Assert.Contains("duplicates", keys);

        // 2. 创建项目与 3 个任务 A、B、C
        var wsRes = await adminClient.GetAsync("/api/workspaces");
        Assert.Equal(HttpStatusCode.OK, wsRes.StatusCode);
        var workspaces = await wsRes.Content.ReadFromJsonAsync<JsonElement>();
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Link Test Project",
            keyPrefix = "LNK"
        });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var taskA = await CreateTaskAsync(adminClient, projId, "Task A");
        var taskB = await CreateTaskAsync(adminClient, projId, "Task B");
        var taskC = await CreateTaskAsync(adminClient, projId, "Task C");

        // 3. 在 B 上用 Inward 方向建立 “B 被 A 阻塞”，应归一化为 A blocks B
        var addBlockedBy = await adminClient.PostAsJsonAsync($"/api/tasks/{taskB.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "blocks",
            direction = "Inward"
        });
        Assert.Equal(HttpStatusCode.OK, addBlockedBy.StatusCode);
        var linkResp = await addBlockedBy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(taskA.Id, linkResp.GetProperty("sourceTaskId").GetGuid());
        Assert.Equal(taskB.Id, linkResp.GetProperty("targetTaskId").GetGuid());
        Assert.Equal("blocks", linkResp.GetProperty("linkTypeKey").GetString());

        var detailA = await GetTaskAsync(adminClient, taskA.Key);
        var detailB = await GetTaskAsync(adminClient, taskB.Key);
        Assert.Equal(0, detailA.GetProperty("unresolvedBlockerCount").GetInt32());
        Assert.Equal(1, detailB.GetProperty("unresolvedBlockerCount").GetInt32());

        var linkOnA = detailA.GetProperty("links").EnumerateArray().Single();
        Assert.Equal("Outward", linkOnA.GetProperty("direction").GetString());
        Assert.Equal("阻塞", linkOnA.GetProperty("perspectiveLabel").GetString());
        Assert.Equal(taskB.Key, linkOnA.GetProperty("counterpartKey").GetString());

        var linkOnB = detailB.GetProperty("links").EnumerateArray().Single();
        Assert.Equal("Inward", linkOnB.GetProperty("direction").GetString());
        Assert.Equal("依赖于（被阻塞）", linkOnB.GetProperty("perspectiveLabel").GetString());
        Assert.Equal(taskA.Key, linkOnB.GetProperty("counterpartKey").GetString());

        // 4. 反向阻塞 B blocks A 必须被判环拦截
        var cycleBlock = await adminClient.PostAsJsonAsync($"/api/tasks/{taskB.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "blocks",
            direction = "Outward"
        });
        Assert.Equal(HttpStatusCode.BadRequest, cycleBlock.StatusCode);

        // 5. 有向非阻塞 precedes：C 先于 A，不计入 unresolvedBlockers，但反向成环应拦截
        var addPrecedes = await adminClient.PostAsJsonAsync($"/api/tasks/{taskC.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "precedes",
            direction = "Outward"
        });
        Assert.Equal(HttpStatusCode.OK, addPrecedes.StatusCode);

        detailA = await GetTaskAsync(adminClient, taskA.Key);
        Assert.Equal(0, detailA.GetProperty("unresolvedBlockerCount").GetInt32());
        var precedesOnA = detailA.GetProperty("links").EnumerateArray()
            .Single(l => l.GetProperty("linkTypeKey").GetString() == "precedes");
        Assert.Equal("Inward", precedesOnA.GetProperty("direction").GetString());
        Assert.Equal("后于（后续）", precedesOnA.GetProperty("perspectiveLabel").GetString());

        var cyclePrecedes = await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskC.Key,
            linkTypeKey = "precedes",
            direction = "Outward"
        });
        Assert.Equal(HttpStatusCode.BadRequest, cyclePrecedes.StatusCode);

        // 6. 对称关联 relates_to 反向重复提交幂等去重
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskC.Key,
            linkTypeKey = "relates_to",
            direction = "Symmetric"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskC.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "relates_to",
            direction = "Symmetric"
        })).StatusCode);

        detailA = await GetTaskAsync(adminClient, taskA.Key);
        Assert.Single(
            detailA.GetProperty("links").EnumerateArray(),
            l => l.GetProperty("linkTypeKey").GetString() == "relates_to");

        // 7. 星图接口返回 Directed 边与语义颜色
        var constellationRes = await adminClient.GetAsync($"/api/starmap?projectId={projId}");
        Assert.Equal(HttpStatusCode.OK, constellationRes.StatusCode);
        var constellation = await constellationRes.Content.ReadFromJsonAsync<JsonElement>();
        var edges = constellation.GetProperty("edges").EnumerateArray().ToList();
        Assert.Contains(edges, e => e.GetProperty("kind").GetString() == "Blocks" && e.GetProperty("linkTypeKey").GetString() == "blocks");
        Assert.Contains(edges, e => e.GetProperty("kind").GetString() == "Directed" && e.GetProperty("linkTypeKey").GetString() == "precedes");

        // 8. JQL isReady() 仅排除 Blocking 阻塞，不排除 precedes；linkedIssues 兼容自定义 key
        var readyRes = await adminClient.GetAsync($"/api/tasks?projectId={projId}&jql={Uri.EscapeDataString("isReady()")}");
        Assert.Equal(HttpStatusCode.OK, readyRes.StatusCode);
        var readyKeys = (await readyRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items").EnumerateArray().Select(t => t.GetProperty("displayKey").GetString()).ToList();
        Assert.Contains(taskA.Key, readyKeys);
        Assert.Contains(taskC.Key, readyKeys);
        Assert.DoesNotContain(taskB.Key, readyKeys);

        var linkedRes = await adminClient.GetAsync($"/api/tasks?projectId={projId}&jql={Uri.EscapeDataString($"linkedIssues(\"{taskC.Key}\", \"precedes\")")}");
        Assert.Equal(HttpStatusCode.OK, linkedRes.StatusCode);
        var linkedKeys = (await linkedRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items").EnumerateArray().Select(t => t.GetProperty("displayKey").GetString()).ToList();
        Assert.Equal([taskA.Key], linkedKeys);

        // 9. 从反向端 Inward 删除 A blocks B 成功
        var rmRes = await adminClient.DeleteAsync($"/api/tasks/{taskB.Key}/links?targetIdOrKey={taskA.Key}&linkTypeKey=blocks&direction=Inward");
        Assert.Equal(HttpStatusCode.NoContent, rmRes.StatusCode);
        detailB = await GetTaskAsync(adminClient, taskB.Key);
        Assert.Equal(0, detailB.GetProperty("unresolvedBlockerCount").GetInt32());

        // 10. 管理员模板套用 + 自定义类型 CRUD + 删除保护
        var tplRes = await adminClient.GetAsync("/api/admin/link-types/templates");
        Assert.Equal(HttpStatusCode.OK, tplRes.StatusCode);
        var templates = await tplRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(templates.GetArrayLength() >= 4);

        var applyRes = await adminClient.PostAsJsonAsync("/api/admin/link-types/apply-template", new
        {
            templateKey = "software-eng",
            disableOthers = false
        });
        Assert.Equal(HttpStatusCode.OK, applyRes.StatusCode);
        var afterApply = await applyRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(afterApply.EnumerateArray(), x => x.GetProperty("key").GetString() == "causes");

        var createCustom = await adminClient.PostAsJsonAsync("/api/admin/link-types", new
        {
            key = "verifies",
            name = "验证",
            outwardLabel = "验证",
            inwardLabel = "被验证于",
            semantics = "Directed",
            enforceAcyclic = true,
            color = "#10b981"
        });
        Assert.Equal(HttpStatusCode.Created, createCustom.StatusCode);
        var customId = (await createCustom.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var blocksDef = defaultTypes.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "blocks");
        var delSystem = await adminClient.DeleteAsync($"/api/admin/link-types/{blocksDef.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.Conflict, delSystem.StatusCode);

        // 自定义类型在被使用前可删除，被引用后 409
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskB.Key,
            linkTypeKey = "verifies",
            direction = "Outward"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await adminClient.DeleteAsync($"/api/admin/link-types/{customId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/tasks/{taskA.Key}/links?targetIdOrKey={taskB.Key}&linkTypeKey=verifies&direction=Outward")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.DeleteAsync($"/api/admin/link-types/{customId}")).StatusCode);
    }

    [Fact]
    public async Task LinkTypes_RegressionGuards_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var workspaces = await (await adminClient.GetAsync("/api/workspaces")).Content.ReadFromJsonAsync<JsonElement>();
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var publicProjId = (await (await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Public Reg Project",
            keyPrefix = "REG",
            visibility = "Workspace"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var privateProjId = (await (await adminClient.PostAsJsonAsync("/api/projects", new
        {
            workspaceId = wsId,
            name = "Private Secret Project",
            keyPrefix = "SEC",
            visibility = "Private"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var taskA = await CreateTaskAsync(adminClient, publicProjId, "Reg A");
        var taskB = await CreateTaskAsync(adminClient, publicProjId, "Reg B");
        var secretTask = await CreateTaskAsync(adminClient, privateProjId, "Secret Task");

        // 1. 反向别名 blocked_by 写入响应应返回 Inward
        var blockedByRes = await adminClient.PostAsJsonAsync($"/api/tasks/{taskB.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "blocked_by"
        });
        Assert.Equal(HttpStatusCode.OK, blockedByRes.StatusCode);
        Assert.Equal("Inward", (await blockedByRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("direction").GetString());

        // 2. precedes 不应被 linkedIssues(..., "relates_to") 误命中；应支持按类型名称匹配
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskB.Key,
            linkTypeKey = "precedes"
        })).StatusCode);

        var relatesRes = await adminClient.GetAsync($"/api/tasks?projectId={publicProjId}&jql={Uri.EscapeDataString($"linkedIssues(\"{taskA.Key}\", \"relates_to\")")}");
        Assert.Equal(HttpStatusCode.OK, relatesRes.StatusCode);
        Assert.Empty((await relatesRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());

        var byNameRes = await adminClient.GetAsync($"/api/tasks?projectId={publicProjId}&jql={Uri.EscapeDataString($"linkedIssues(\"{taskA.Key}\", \"先后顺序\")")}");
        Assert.Equal(HttpStatusCode.OK, byNameRes.StatusCode);
        var byNameKeys = (await byNameRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("items").EnumerateArray().Select(x => x.GetProperty("displayKey").GetString()).ToList();
        Assert.Equal([taskB.Key], byNameKeys);

        // 3. RemoveLink 404 返回统一 ApiErrorResponse JSON
        var missingTaskRm = await adminClient.DeleteAsync($"/api/tasks/NOPE-999/links?targetIdOrKey={taskA.Key}&linkTypeKey=blocks");
        Assert.Equal(HttpStatusCode.NotFound, missingTaskRm.StatusCode);
        Assert.Equal("task_not_found", (await missingTaskRm.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var missingLinkRm = await adminClient.DeleteAsync($"/api/tasks/{taskA.Key}/links?targetIdOrKey={taskB.Key}&linkTypeKey=duplicates");
        Assert.Equal(HttpStatusCode.NotFound, missingLinkRm.StatusCode);
        Assert.Equal("link_not_found", (await missingLinkRm.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 4. RemoveLink 反向别名 duplicated_by 省略 direction 时仅删除 Inward 方向，保留反向边
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskB.Key,
            linkTypeKey = "duplicates",
            direction = "Outward"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskB.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "duplicates",
            direction = "Outward"
        })).StatusCode);

        var rmDupBy = await adminClient.DeleteAsync($"/api/tasks/{taskB.Key}/links?targetIdOrKey={taskA.Key}&linkTypeKey=duplicated_by");
        Assert.Equal(HttpStatusCode.NoContent, rmDupBy.StatusCode);

        var detailB = await GetTaskAsync(adminClient, taskB.Key);
        var dupLinksOnB = detailB.GetProperty("links").EnumerateArray()
            .Where(l => l.GetProperty("linkTypeKey").GetString() == "duplicates")
            .ToList();
        Assert.Single(dupLinksOnB);
        Assert.Equal("Outward", dupLinksOnB[0].GetProperty("direction").GetString());

        // 5. 非管理员查询 /api/link-types 时 usageCount 固定为 0；详情 links 过滤无权访问的 Private 对端
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = secretTask.Key,
            linkTypeKey = "relates_to",
            direction = "Symmetric"
        })).StatusCode);

        var createUserRes = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username = "regmember",
            displayName = "Reg Member",
            email = "regmember@noa.test",
            password = "RegPassword!123",
            isInstanceAdmin = false
        });
        Assert.Equal(HttpStatusCode.Created, createUserRes.StatusCode);
        var memberSession = await AuthTestHelpers.LoginAsync(anon, "regmember", "RegPassword!123");
        var adminWorkspaces = await adminClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var adminWsId = adminWorkspaces[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PutAsJsonAsync(
            $"/api/workspaces/{adminWsId}/members/{memberSession.PrincipalId}",
            new { role = "Member" })).StatusCode);

        var memberClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(memberClient, memberSession.AccessToken);
        memberClient.DefaultRequestHeaders.Add("X-Workspace-Id", adminWsId.ToString());

        var memberTypes = await (await memberClient.GetAsync("/api/link-types")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.All(memberTypes.EnumerateArray(), item => Assert.Equal(0, item.GetProperty("usageCount").GetInt32()));

        var adminTypes = await (await adminClient.GetAsync("/api/link-types")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(adminTypes.EnumerateArray(), item => item.GetProperty("usageCount").GetInt32() > 0);

        var memberDetailA = await GetTaskAsync(memberClient, taskA.Key);
        Assert.DoesNotContain(
            memberDetailA.GetProperty("links").EnumerateArray(),
            l => l.GetProperty("counterpartKey").GetString() == secretTask.Key);

        // 6. 校验 invalid_color、ApplyTemplate 不覆写在用非系统类型语义、开启防成环检出存量环路
        var badColor = await adminClient.PostAsJsonAsync("/api/admin/link-types", new
        {
            key = "bad_color_type",
            name = "坏颜色",
            outwardLabel = "正",
            inwardLabel = "反",
            semantics = "Directed",
            color = "not-a-color"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badColor.StatusCode);
        Assert.Equal("invalid_color", (await badColor.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var causesCreate = await adminClient.PostAsJsonAsync("/api/admin/link-types", new
        {
            key = "causes",
            name = "导致",
            outwardLabel = "导致",
            inwardLabel = "导致",
            semantics = "Symmetric",
            color = "#10b981"
        });
        Assert.Equal(HttpStatusCode.Created, causesCreate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskB.Key,
            linkTypeKey = "causes"
        })).StatusCode);

        var applyRes = await adminClient.PostAsJsonAsync("/api/admin/link-types/apply-template", new
        {
            templateKey = "software-eng",
            disableOthers = false
        });
        Assert.Equal(HttpStatusCode.OK, applyRes.StatusCode);
        var causesAfter = (await applyRes.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray().Single(x => x.GetProperty("key").GetString() == "causes");
        Assert.Equal("Symmetric", causesAfter.GetProperty("semantics").GetString());

        var cyclicCreate = await adminClient.PostAsJsonAsync("/api/admin/link-types", new
        {
            key = "cyclic_dir",
            name = "可成环有向",
            outwardLabel = "指向",
            inwardLabel = "被指向",
            semantics = "Directed",
            enforceAcyclic = false,
            color = "#6366f1"
        });
        Assert.Equal(HttpStatusCode.Created, cyclicCreate.StatusCode);
        var cyclicId = (await cyclicCreate.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskB.Key,
            linkTypeKey = "cyclic_dir"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskB.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "cyclic_dir"
        })).StatusCode);

        var enableAcyclic = await adminClient.PatchAsJsonAsync($"/api/admin/link-types/{cyclicId}", new
        {
            enforceAcyclic = true
        });
        Assert.Equal(HttpStatusCode.Conflict, enableAcyclic.StatusCode);
        Assert.Equal("existing_cycle_detected", (await enableAcyclic.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CrossTypeDagCycle_ParentCycle_UnlinkAudit_AndDirectionalJql_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var workspaces = await adminClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var wsId = workspaces[0].GetProperty("id").GetGuid();

        var projRes = await adminClient.PostAsJsonAsync("/api/projects", new { workspaceId = wsId, name = "DAG Hardening", keyPrefix = "DAG" });
        Assert.Equal(HttpStatusCode.Created, projRes.StatusCode);
        var projectId = (await projRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var taskA = await CreateTaskAsync(adminClient, projectId, "Task A");
        var taskB = await CreateTaskAsync(adminClient, projectId, "Task B");
        var taskC = await CreateTaskAsync(adminClient, projectId, "Task C");

        // 1. 跨关联类型 DAG 闭环检测：A blocks B, B precedes C, C blocks A / C precedes A 均应拒绝
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskA.Key}/links", new
        {
            targetIdOrKey = taskB.Key,
            linkTypeKey = "blocks"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsJsonAsync($"/api/tasks/{taskB.Key}/links", new
        {
            targetIdOrKey = taskC.Key,
            linkTypeKey = "precedes"
        })).StatusCode);

        var crossBlocksCycle = await adminClient.PostAsJsonAsync($"/api/tasks/{taskC.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "blocks"
        });
        Assert.Equal(HttpStatusCode.BadRequest, crossBlocksCycle.StatusCode);

        var crossPrecedesCycle = await adminClient.PostAsJsonAsync($"/api/tasks/{taskC.Key}/links", new
        {
            targetIdOrKey = taskA.Key,
            linkTypeKey = "precedes"
        });
        Assert.Equal(HttpStatusCode.BadRequest, crossPrecedesCycle.StatusCode);

        // 2. 方向化 JQL linkedIssues：blocked_by/depends_on 只返回 inward，blocks 只返回 outward，any 返回双向
        var blockedByB = await adminClient.GetFromJsonAsync<JsonElement>($"/api/tasks?jql={Uri.EscapeDataString($"linkedIssues(\"{taskB.Key}\", \"blocked_by\")")}");
        Assert.Contains(blockedByB.GetProperty("items").EnumerateArray(), x => x.GetProperty("displayKey").GetString() == taskA.Key);
        Assert.DoesNotContain(blockedByB.GetProperty("items").EnumerateArray(), x => x.GetProperty("displayKey").GetString() == taskC.Key);

        var blockedByA = await adminClient.GetFromJsonAsync<JsonElement>($"/api/tasks?jql={Uri.EscapeDataString($"linkedIssues(\"{taskA.Key}\", \"blocked_by\")")}");
        Assert.Empty(blockedByA.GetProperty("items").EnumerateArray());

        var blocksFromA = await adminClient.GetFromJsonAsync<JsonElement>($"/api/tasks?jql={Uri.EscapeDataString($"linkedIssues(\"{taskA.Key}\", \"blocks\")")}");
        Assert.Contains(blocksFromA.GetProperty("items").EnumerateArray(), x => x.GetProperty("displayKey").GetString() == taskB.Key);

        var followsC = await adminClient.GetFromJsonAsync<JsonElement>($"/api/tasks?jql={Uri.EscapeDataString($"linkedIssues(\"{taskC.Key}\", \"follows\")")}");
        Assert.Contains(followsC.GetProperty("items").EnumerateArray(), x => x.GetProperty("displayKey").GetString() == taskB.Key);

        var anyFromB = await adminClient.GetFromJsonAsync<JsonElement>($"/api/tasks?jql={Uri.EscapeDataString($"linkedIssues(\"{taskB.Key}\", \"blocks\", \"any\")")}");
        Assert.Contains(anyFromB.GetProperty("items").EnumerateArray(), x => x.GetProperty("displayKey").GetString() == taskA.Key);

        // 3. 删除关联写入 UNLINKED 审计日志
        var unlinkRes = await adminClient.DeleteAsync($"/api/tasks/{taskC.Key}/links?targetIdOrKey={Uri.EscapeDataString(taskB.Key)}&linkTypeKey=follows");
        Assert.Equal(HttpStatusCode.NoContent, unlinkRes.StatusCode);

        var detailB = await GetTaskAsync(adminClient, taskB.Key);
        Assert.Contains(detailB.GetProperty("activities").EnumerateArray(), a => a.GetProperty("action").GetString() == "UNLINKED");
        var detailC = await GetTaskAsync(adminClient, taskC.Key);
        Assert.Contains(detailC.GetProperty("activities").EnumerateArray(), a => a.GetProperty("action").GetString() == "UNLINKED");

        // 4. 父任务层级环路校验与 ParentKey/ParentTitle 返回
        var setParentB = await adminClient.PatchAsJsonAsync($"/api/tasks/{taskB.Key}", new { parentTaskId = taskA.Id });
        Assert.Equal(HttpStatusCode.OK, setParentB.StatusCode);
        var setParentC = await adminClient.PatchAsJsonAsync($"/api/tasks/{taskC.Key}", new { parentTaskId = taskB.Id });
        Assert.Equal(HttpStatusCode.OK, setParentC.StatusCode);

        var detailCWithParent = await GetTaskAsync(adminClient, taskC.Key);
        Assert.Equal(taskB.Key, detailCWithParent.GetProperty("parentKey").GetString());
        Assert.Equal("Task B", detailCWithParent.GetProperty("parentTitle").GetString());

        var listWithParent = await adminClient.GetFromJsonAsync<JsonElement>("/api/tasks?projectKey=DAG");
        var listItemC = listWithParent.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("displayKey").GetString() == taskC.Key);
        Assert.Equal(taskB.Key, listItemC.GetProperty("parentKey").GetString());

        var selfParentRes = await adminClient.PatchAsJsonAsync($"/api/tasks/{taskA.Key}", new { parentTaskId = taskA.Id });
        Assert.Equal(HttpStatusCode.BadRequest, selfParentRes.StatusCode);

        var ancestorCycleRes = await adminClient.PatchAsJsonAsync($"/api/tasks/{taskA.Key}", new { parentTaskId = taskC.Id });
        Assert.Equal(HttpStatusCode.BadRequest, ancestorCycleRes.StatusCode);

        var missingParentRes = await adminClient.PatchAsJsonAsync($"/api/tasks/{taskA.Key}", new { parentTaskId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, missingParentRes.StatusCode);

        // 5. 不存在的 rootTask 返回 404
        var missingRoot = await adminClient.GetAsync("/api/starmap?rootTask=DAG-99999");
        Assert.Equal(HttpStatusCode.NotFound, missingRoot.StatusCode);
    }

    private static async Task<(Guid Id, string Key)> CreateTaskAsync(HttpClient client, Guid projectId, string title)
    {
        var res = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId,
            title
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("id").GetGuid(), body.GetProperty("displayKey").GetString()!);
    }

    private static async Task<JsonElement> GetTaskAsync(HttpClient client, string key)
    {
        var res = await client.GetAsync($"/api/tasks/{key}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }
}
