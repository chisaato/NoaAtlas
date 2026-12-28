using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class WorkflowAndLabelSetTemplatesTests
{
    [Fact]
    public async Task SystemDevWorkflow_ReadOnly_Clone_StrictTransitions_AndSafeStateDeletion_WorkEndToEnd()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        // 1. 验证系统内置 dev 五态严格流转模板已幂等播种
        var workflows = (await (await client.GetAsync("/api/workflows")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToList();
        var devWf = workflows.Single(w => w.GetProperty("key").GetString() == "dev");
        var devWfId = devWf.GetProperty("id").GetGuid();
        Assert.True(devWf.GetProperty("isSystem").GetBoolean());
        Assert.True(devWf.GetProperty("strictTransitions").GetBoolean());
        var devStates = devWf.GetProperty("states").EnumerateArray().ToList();
        Assert.Equal(5, devStates.Count);
        Assert.True(devWf.GetProperty("transitions").EnumerateArray().Count() >= 8);

        // 2. 系统模板只读：不可 PATCH，不可 DELETE
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync($"/api/workflows/{devWfId}", new { name = "Hacked" })).StatusCode);
        var deleteSystemRes = await client.DeleteAsync($"/api/workflows/{devWfId}");
        Assert.Equal(HttpStatusCode.Conflict, deleteSystemRes.StatusCode);
        Assert.Equal("workflow_in_use", (await deleteSystemRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 3. Clone 系统 dev 模板到工作区模板库
        var cloneRes = await client.PostAsJsonAsync($"/api/workflows/{devWfId}/clone", new
        {
            name = "团队研发流",
            key = "team-dev"
        });
        Assert.Equal(HttpStatusCode.Created, cloneRes.StatusCode);
        var clonedWf = await cloneRes.Content.ReadFromJsonAsync<JsonElement>();
        var clonedWfId = clonedWf.GetProperty("id").GetGuid();
        Assert.False(clonedWf.GetProperty("isSystem").GetBoolean());
        Assert.True(clonedWf.GetProperty("strictTransitions").GetBoolean());

        var stateByName = clonedWf.GetProperty("states").EnumerateArray()
            .ToDictionary(s => s.GetProperty("name").GetString()!, s => s.GetProperty("id").GetGuid());

        // 4. 创建使用该严格流转模板的项目与任务，验证合法流转放行 & 非法流转 400 invalid_state_transition
        var projId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Strict Dev Project",
            keyPrefix = "SDEV",
            workflowId = clonedWfId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var taskKey = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = projId,
            title = "Strict Transition Task"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        // 非法跳级：待办 -> 已完成 必须被拦截并返回 400 invalid_state_transition（消息含允许目标状态）
        var illegalRes = await client.PatchAsJsonAsync($"/api/tasks/{taskKey}", new
        {
            stateId = stateByName["已完成"]
        });
        Assert.Equal(HttpStatusCode.BadRequest, illegalRes.StatusCode);
        var illegalBody = await illegalRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_state_transition", illegalBody.GetProperty("code").GetString());
        Assert.Contains("开发中", illegalBody.GetProperty("error").GetString());

        // 合法链式流转：待办 -> 开发中 -> 评审中
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{taskKey}", new { stateId = stateByName["开发中"] })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{taskKey}", new { stateId = stateByName["评审中"] })).StatusCode);

        // 5. 编辑工作流删除被占用的「评审中」状态：不带 removedStateMappings 返 409 workflow_state_in_use
        var keptStates = clonedWf.GetProperty("states").EnumerateArray()
            .Where(s => s.GetProperty("name").GetString() != "评审中")
            .Select(s => new
            {
                id = s.GetProperty("id").GetGuid(),
                name = s.GetProperty("name").GetString(),
                category = s.GetProperty("category").GetString(),
                color = s.GetProperty("color").GetString(),
                sortOrder = s.GetProperty("sortOrder").GetInt32(),
                isDefault = s.GetProperty("isDefault").GetBoolean()
            })
            .ToList();

        var conflictDeleteState = await client.PatchAsJsonAsync($"/api/workflows/{clonedWfId}", new
        {
            states = keptStates
        });
        Assert.Equal(HttpStatusCode.Conflict, conflictDeleteState.StatusCode);
        var conflictBody = await conflictDeleteState.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("workflow_state_in_use", conflictBody.GetProperty("code").GetString());
        var affected = conflictBody.GetProperty("affectedStates").EnumerateArray().Single();
        Assert.Equal(stateByName["评审中"], affected.GetProperty("stateId").GetGuid());
        Assert.Equal(1, affected.GetProperty("taskCount").GetInt32());

        // 传入外部未知状态 ID 作为 removedStateMappings 目标时必须返 400 invalid_state_mapping（不能 500 崩溃）
        var badTargetDeleteState = await client.PatchAsJsonAsync($"/api/workflows/{clonedWfId}", new
        {
            states = keptStates,
            removedStateMappings = new Dictionary<Guid, Guid>
            {
                [stateByName["评审中"]] = Guid.CreateVersion7()
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTargetDeleteState.StatusCode);
        Assert.Equal("invalid_state_mapping", (await badTargetDeleteState.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 带 removedStateMappings 将「评审中」任务原子迁移到「测试中」后删除「评审中」
        var okDeleteState = await client.PatchAsJsonAsync($"/api/workflows/{clonedWfId}", new
        {
            states = keptStates,
            removedStateMappings = new Dictionary<Guid, Guid>
            {
                [stateByName["评审中"]] = stateByName["测试中"]
            }
        });
        Assert.Equal(HttpStatusCode.OK, okDeleteState.StatusCode);
        var updatedWf = await okDeleteState.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, updatedWf.GetProperty("states").EnumerateArray().Count());

        var taskAfterMigration = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{taskKey}");
        Assert.Equal(stateByName["测试中"], taskAfterMigration.GetProperty("stateId").GetGuid());

        // 被项目引用的工作流不可删除
        var deleteInUseWf = await client.DeleteAsync($"/api/workflows/{clonedWfId}");
        Assert.Equal(HttpStatusCode.Conflict, deleteInUseWf.StatusCode);
        Assert.Equal("workflow_in_use", (await deleteInUseWf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ProjectTemplateMigration_IncludesInheritedChildren_AndWorkspaceDefaultsWork()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var client = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(client, adminSession.AccessToken);

        var workflows = (await (await client.GetAsync("/api/workflows")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToList();
        var simpleWf = workflows.Single(w => w.GetProperty("key").GetString() == "simple");
        var devWf = workflows.Single(w => w.GetProperty("key").GetString() == "dev");
        var todoWf = workflows.Single(w => w.GetProperty("key").GetString() == "todo");

        var simpleWfId = simpleWf.GetProperty("id").GetGuid();
        var devWfId = devWf.GetProperty("id").GetGuid();
        var todoWfId = todoWf.GetProperty("id").GetGuid();

        // 1. 切换 Workspace 默认工作流为 dev，新建未显式指定工作流的非隐式项目应自动继承 dev
        var setDefaultWfRes = await client.PostAsync($"/api/workflows/{devWfId}/set-default", null);
        Assert.Equal(HttpStatusCode.OK, setDefaultWfRes.StatusCode);
        Assert.True((await setDefaultWfRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isWorkspaceDefault").GetBoolean());

        var inheritedDefaultProj = await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Inherits Workspace Default",
            keyPrefix = "IWSD"
        })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(devWfId, inheritedDefaultProj.GetProperty("effectiveWorkflowId").GetGuid());

        // 2. 构建项目树：Parent (simpleWf) -> ChildInherited (WorkflowId=null) & ChildOverride (todoWf)
        var parentId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Migration Parent",
            keyPrefix = "MPAR",
            workflowId = simpleWfId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var childInheritedId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Inherited Child",
            parentId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var childOverrideId = (await (await client.PostAsJsonAsync("/api/projects", new
        {
            name = "Override Child",
            parentId,
            workflowId = todoWfId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var simpleActiveId = simpleWf.GetProperty("states").EnumerateArray()
            .Single(s => s.GetProperty("category").GetString() == "Active").GetProperty("id").GetGuid();
        var simpleOpenId = simpleWf.GetProperty("states").EnumerateArray()
            .Single(s => s.GetProperty("category").GetString() == "Open").GetProperty("id").GetGuid();

        var parentTaskKey = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = parentId,
            title = "Parent Active Task",
            stateId = simpleActiveId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        var childTaskKey = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = childInheritedId,
            title = "Child Open Task",
            stateId = simpleOpenId
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;

        var overrideTaskKey = (await (await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = childOverrideId,
            title = "Override Child Task"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayKey").GetString()!;
        var overrideInitialStateId = (await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{overrideTaskKey}")).GetProperty("stateId").GetGuid();

        // 3. 直接 PATCH /api/projects/{parentId} 切换 workflowId 必须被 409 workflow_migration_required 拦截
        var directSwitchRes = await client.PatchAsJsonAsync($"/api/projects/{parentId}", new
        {
            workflowId = devWfId
        });
        Assert.Equal(HttpStatusCode.Conflict, directSwitchRes.StatusCode);
        Assert.Equal("workflow_migration_required", (await directSwitchRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 4. 预览工作流迁移：必须包含 parent + childInherited（2 个任务），不包含 childOverride
        var wfPreviewRes = await client.GetAsync($"/api/projects/{parentId}/workflow-migration-preview?targetWorkflowId={devWfId}");
        Assert.Equal(HttpStatusCode.OK, wfPreviewRes.StatusCode);
        var wfPreview = await wfPreviewRes.Content.ReadFromJsonAsync<JsonElement>();
        var affectedProjIds = wfPreview.GetProperty("affectedProjectIds").EnumerateArray().Select(x => x.GetGuid()).ToHashSet();
        Assert.Contains(parentId, affectedProjIds);
        Assert.Contains(childInheritedId, affectedProjIds);
        Assert.DoesNotContain(childOverrideId, affectedProjIds);
        Assert.Equal(2, wfPreview.GetProperty("totalAffectedTasks").GetInt32());

        var devClosedId = devWf.GetProperty("states").EnumerateArray()
            .Single(s => s.GetProperty("category").GetString() == "Closed").GetProperty("id").GetGuid();
        var devInProgressId = devWf.GetProperty("states").EnumerateArray()
            .Single(s => s.GetProperty("name").GetString() == "开发中").GetProperty("id").GetGuid();

        // 执行原子迁移：Active -> 已完成（验证同步设置 closedAt），Open -> 开发中
        var applyWfRes = await client.PostAsJsonAsync($"/api/projects/{parentId}/workflow", new
        {
            targetWorkflowId = devWfId,
            stateMappings = new Dictionary<Guid, Guid>
            {
                [simpleActiveId] = devClosedId,
                [simpleOpenId] = devInProgressId
            }
        });
        Assert.Equal(HttpStatusCode.OK, applyWfRes.StatusCode);

        var migratedParentTask = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{parentTaskKey}");
        Assert.Equal(devClosedId, migratedParentTask.GetProperty("stateId").GetGuid());
        Assert.NotEqual(JsonValueKind.Null, migratedParentTask.GetProperty("closedAt").ValueKind);

        var migratedChildTask = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{childTaskKey}");
        Assert.Equal(devInProgressId, migratedChildTask.GetProperty("stateId").GetGuid());

        // 独立覆写工作流的子项目任务丝毫不受影响
        var untouchedOverrideTask = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{overrideTaskKey}");
        Assert.Equal(overrideInitialStateId, untouchedOverrideTask.GetProperty("stateId").GetGuid());

        // 5. 标签集迁移预览与原子迁移（含继承子项目与默认标签集切换）
        var defaultLabels = (await (await client.GetAsync("/api/labels")).Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .ToDictionary(l => l.GetProperty("name").GetString()!, l => l.GetProperty("id").GetGuid());

        // 给父项目和继承子项目的任务打上默认标签集的 Bug 与 needs-info
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{parentTaskKey}", new
        {
            labelIds = new[] { defaultLabels["Bug"], defaultLabels["needs-info"] }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/tasks/{childTaskKey}", new
        {
            labelIds = new[] { defaultLabels["Bug"] }
        })).StatusCode);

        // 新建目标标签集（含 Defect 与 Triage）
        var targetSetId = (await (await client.PostAsJsonAsync("/api/label-sets", new
        {
            name = "QA Target Set"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var defectLabelId = (await (await client.PostAsJsonAsync("/api/labels", new
        {
            labelSetId = targetSetId,
            name = "Defect",
            color = "#ef4444",
            groupKey = "type",
            groupName = "类型"
        })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 预览标签集迁移
        var lsPreviewRes = await client.GetAsync($"/api/projects/{parentId}/label-set-migration-preview?targetLabelSetId={targetSetId}");
        Assert.Equal(HttpStatusCode.OK, lsPreviewRes.StatusCode);
        var lsPreview = await lsPreviewRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, lsPreview.GetProperty("totalAffectedTasks").GetInt32());

        // 执行标签集原子迁移：Bug -> Defect，needs-info -> null（移除）
        var applyLsRes = await client.PostAsJsonAsync($"/api/projects/{parentId}/label-set", new
        {
            targetLabelSetId = targetSetId,
            labelMappings = new Dictionary<Guid, Guid?>
            {
                [defaultLabels["Bug"]] = defectLabelId,
                [defaultLabels["needs-info"]] = null
            }
        });
        Assert.Equal(HttpStatusCode.OK, applyLsRes.StatusCode);
        var updatedProject = await applyLsRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(targetSetId, updatedProject.GetProperty("labelSetId").GetGuid());
        Assert.Equal(targetSetId, updatedProject.GetProperty("effectiveLabelSetId").GetGuid());

        var pTaskAfterLs = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{parentTaskKey}");
        Assert.Equal(["Defect"], pTaskAfterLs.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToList());

        var cTaskAfterLs = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{childTaskKey}");
        Assert.Equal(["Defect"], cTaskAfterLs.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToList());

        // 被项目引用的标签集不可删除（409 label_set_in_use）
        var delInUseSet = await client.DeleteAsync($"/api/label-sets/{targetSetId}");
        Assert.Equal(HttpStatusCode.Conflict, delInUseSet.StatusCode);
        Assert.Equal("label_set_in_use", (await delInUseSet.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 切换工作区默认标签集
        var setDefaultLsRes = await client.PostAsync($"/api/label-sets/{targetSetId}/set-default", null);
        Assert.Equal(HttpStatusCode.OK, setDefaultLsRes.StatusCode);
        Assert.True((await setDefaultLsRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isDefault").GetBoolean());
    }
}
