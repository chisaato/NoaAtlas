using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class GuestIsolationAndSharingTests
{
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x08, 0xD7, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x03, 0x01, 0x01, 0x00, 0x18, 0xDD, 0x8D,
        0xB0, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    private static async Task<TestSession> CreateUserAndLoginAsync(
        AtlasWebApplicationFactory factory,
        HttpClient adminClient,
        string username,
        string password = "UserPassword!2026")
    {
        var createRes = await adminClient.PostAsJsonAsync("/api/admin/users", new
        {
            username,
            displayName = username,
            email = $"{username}@noa.test",
            password,
            isInstanceAdmin = false
        });
        var body = await createRes.Content.ReadAsStringAsync();
        Assert.True(createRes.StatusCode == HttpStatusCode.Created, $"创建用户失败: {(int)createRes.StatusCode} {body}");

        var anon = factory.CreateApiClient();
        return await AuthTestHelpers.LoginAsync(anon, username, password);
    }

    private static MultipartFormDataContent BuildFileForm(
        byte[] content,
        string fileName,
        string contentType,
        Guid? projectId = null,
        Guid? taskId = null)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(fileContent, "file", fileName);
        if (projectId.HasValue)
        {
            form.Add(new StringContent(projectId.Value.ToString()), "projectId");
        }
        if (taskId.HasValue)
        {
            form.Add(new StringContent(taskId.Value.ToString()), "taskId");
        }
        return form;
    }

    [Fact]
    public async Task Guest_SingleProjectSharing_IsolatesMetadata_AndAllowsTasksAndAttachments()
    {
        await using var s3 = await InProcessS3Server.StartAsync();
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["Storage:MaxFileSizeBytes"] = (1024 * 1024).ToString(),
            ["Storage:S3:Endpoint"] = s3.Endpoint,
            ["Storage:S3:Region"] = "us-east-1",
            ["Storage:S3:Bucket"] = "noa-atlas-test",
            ["Storage:S3:AccessKeyId"] = "test-access-key",
            ["Storage:S3:SecretAccessKey"] = "test-secret-key",
            ["Storage:S3:ForcePathStyle"] = "true"
        });

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var ownerSession = await CreateUserAndLoginAsync(factory, adminClient, "owner_alpha");
        var guestFriendSession = await CreateUserAndLoginAsync(factory, adminClient, "friend_guest");
        var otherGuestSession = await CreateUserAndLoginAsync(factory, adminClient, "other_guest");
        var normalMemberSession = await CreateUserAndLoginAsync(factory, adminClient, "normal_member");

        var ownerClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(ownerClient, ownerSession.AccessToken);
        var friendClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(friendClient, guestFriendSession.AccessToken);

        // 1. Owner 在自己的 Workspace 下创建多个不同可见性的项目：
        //    - Noa Atlas (Shared, 授权给 friend_guest)
        //    - Secret Private (Private)
        //    - Team Internal (Workspace, normal_member 可见但 friend_guest 不可见)
        //    - Other Shared (Shared, 授权给 other_guest)
        var ownerWorkspaces = await ownerClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var ownerWsId = ownerWorkspaces.EnumerateArray().First(w => w.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();

        ownerClient.DefaultRequestHeaders.Add("X-Workspace-Id", ownerWsId.ToString());
        friendClient.DefaultRequestHeaders.Add("X-Workspace-Id", ownerWsId.ToString());

        var noaAtlasRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Noa Atlas",
            keyPrefix = "ATLAS",
            visibility = "Shared"
        });
        Assert.Equal(HttpStatusCode.Created, noaAtlasRes.StatusCode);
        var noaAtlasId = (await noaAtlasRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var privateProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Secret Private",
            keyPrefix = "PRIV",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, privateProjRes.StatusCode);
        var privateProjId = (await privateProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var teamProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Team Internal",
            keyPrefix = "TEAM",
            visibility = "Workspace"
        });
        Assert.Equal(HttpStatusCode.Created, teamProjRes.StatusCode);
        var teamProjId = (await teamProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var otherSharedRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Other Shared",
            keyPrefix = "OTHR",
            visibility = "Shared"
        });
        Assert.Equal(HttpStatusCode.Created, otherSharedRes.StatusCode);
        var otherSharedId = (await otherSharedRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 2. 加入成员：friend_guest(Guest), other_guest(Guest), normal_member(Member)
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/workspaces/{ownerWsId}/members/{guestFriendSession.PrincipalId}", new { role = "Guest" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/workspaces/{ownerWsId}/members/{otherGuestSession.PrincipalId}", new { role = "Guest" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/workspaces/{ownerWsId}/members/{normalMemberSession.PrincipalId}", new { role = "Member" })).StatusCode);

        // 仅给 friend_guest 授 Noa Atlas Member；给 other_guest 授 Other Shared Member
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/projects/{noaAtlasId}/acl", new
        {
            principalId = guestFriendSession.PrincipalId,
            role = "Member"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/projects/{otherSharedId}/acl", new
        {
            principalId = otherGuestSession.PrincipalId,
            role = "Member"
        })).StatusCode);

        // 3. 验证 ProjectCount 脱敏（friend_guest 只能看到 1 个项目，而非 Owner 的 5 个项目）
        var friendWorkspaces = await friendClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var friendOwnerWs = friendWorkspaces.EnumerateArray().First(w => w.GetProperty("id").GetGuid() == ownerWsId);
        Assert.Equal("Guest", friendOwnerWs.GetProperty("myRole").GetString());
        Assert.Equal(1, friendOwnerWs.GetProperty("projectCount").GetInt32());

        var friendSingleWs = await friendClient.GetFromJsonAsync<JsonElement>($"/api/workspaces/{ownerWsId}");
        Assert.Equal(1, friendSingleWs.GetProperty("projectCount").GetInt32());

        // 4. 验证 Guest 不能查看空间成员通讯录，GET /api/principals 仅返回共享项目协作者（owner_alpha 与本人）
        Assert.Equal(HttpStatusCode.Forbidden, (await friendClient.GetAsync($"/api/workspaces/{ownerWsId}/members")).StatusCode);

        var friendPrincipals = await friendClient.GetFromJsonAsync<JsonElement>("/api/principals");
        var principalIds = friendPrincipals.EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToHashSet();
        Assert.Contains(ownerSession.PrincipalId, principalIds);
        Assert.Contains(guestFriendSession.PrincipalId, principalIds);
        Assert.DoesNotContain(otherGuestSession.PrincipalId, principalIds);
        Assert.DoesNotContain(normalMemberSession.PrincipalId, principalIds);

        // 5. 验证 Guest 禁止创建顶层项目与子项目（即使对父项目持有 Member，或传入不存在的 parentId 也必须直接返回 403，不暴露 UUID 存在性）
        Assert.Equal(HttpStatusCode.Forbidden, (await friendClient.PostAsJsonAsync("/api/projects", new { name = "Guest Top" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friendClient.PostAsJsonAsync("/api/projects", new { name = "Guest Child", parentId = noaAtlasId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friendClient.PostAsJsonAsync("/api/projects", new { name = "Guest Probe", parentId = Guid.NewGuid() })).StatusCode);

        // 6. 验证 Cycles：创建 2 个 Cycle（一个含 Noa Atlas 任务，一个空 Cycle），Guest 仅能看到含可见任务的 Cycle
        var visibleTaskRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = noaAtlasId,
            title = "Shared Parent Task"
        });
        Assert.Equal(HttpStatusCode.OK, visibleTaskRes.StatusCode);
        var visibleTaskId = (await visibleTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var cycleVisibleRes = await ownerClient.PostAsJsonAsync("/api/cycles", new { name = "Visible Cycle" });
        var cycleVisibleId = (await cycleVisibleRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.PostAsJsonAsync($"/api/cycles/{cycleVisibleId}/tasks", new { taskIdOrKey = visibleTaskId.ToString() })).StatusCode);

        var cycleEmptyRes = await ownerClient.PostAsJsonAsync("/api/cycles", new { name = "Hidden Empty Cycle" });
        var cycleEmptyId = (await cycleEmptyRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var friendCycles = await friendClient.GetFromJsonAsync<JsonElement>("/api/cycles");
        var friendCycleIds = friendCycles.EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(cycleVisibleId, friendCycleIds);
        Assert.DoesNotContain(cycleEmptyId, friendCycleIds);

        // 7. 验证任务详情边缘过滤：私有子任务与无权挂载项目对 Guest 不可见
        var secretChildRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = privateProjId,
            parentTaskId = visibleTaskId,
            title = "Private Secret Subtask"
        });
        Assert.Equal(HttpStatusCode.OK, secretChildRes.StatusCode);
        var secretChildId = (await secretChildRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var publicChildRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = noaAtlasId,
            parentTaskId = visibleTaskId,
            title = "Visible Subtask"
        });
        Assert.Equal(HttpStatusCode.OK, publicChildRes.StatusCode);
        var publicChildId = (await publicChildRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Owner 把 visibleTaskId 额外挂载到 teamProjId（Guest 无权）
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.PostAsync($"/api/tasks/{visibleTaskId}/projects/{teamProjId}", null)).StatusCode);

        var friendDetail = await friendClient.GetFromJsonAsync<JsonElement>($"/api/tasks/{visibleTaskId}");
        Assert.Equal(1, friendDetail.GetProperty("childTotal").GetInt32());
        var childrenIds = friendDetail.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(publicChildId, childrenIds);
        Assert.DoesNotContain(secretChildId, childrenIds);
        var mountedIds = friendDetail.GetProperty("mountedProjectIds").EnumerateArray().Select(x => x.GetGuid()).ToList();
        Assert.DoesNotContain(teamProjId, mountedIds);

        // 8. 验证 Guest 在 Noa Atlas 下可新建任务、评论并上传/预览/下载附件
        var friendTaskRes = await friendClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = noaAtlasId,
            title = "Friend feedback issue"
        });
        Assert.Equal(HttpStatusCode.OK, friendTaskRes.StatusCode);
        var friendTaskId = (await friendTaskRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await friendClient.PostAsJsonAsync($"/api/tasks/{friendTaskId}/activities", new
        {
            contentMd = "附上截图反馈"
        })).StatusCode);

        using var uploadForm = BuildFileForm(MinimalPng, "feedback.png", "image/png", projectId: noaAtlasId, taskId: friendTaskId);
        var uploadRes = await friendClient.PostAsync("/api/attachments", uploadForm);
        Assert.Equal(HttpStatusCode.Created, uploadRes.StatusCode);
        var attachmentId = (await uploadRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Owner 和 Guest 都能下载该附件
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.GetAsync($"/api/attachments/{attachmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await friendClient.GetAsync($"/api/attachments/{attachmentId}")).StatusCode);
    }

    [Fact]
    public async Task Lookup_OneStepSharing_CrossWorkspaceShortKey_AndStarredSummary_WorkAsExpected()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anon = factory.CreateApiClient();
        var adminSession = await AuthTestHelpers.LoginAsync(anon);
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, adminSession.AccessToken);

        var ownerSession = await CreateUserAndLoginAsync(factory, adminClient, "owner_two");
        var outsiderSession = await CreateUserAndLoginAsync(factory, adminClient, "invitee_user");
        var projectAdminOnlySession = await CreateUserAndLoginAsync(factory, adminClient, "proj_admin_only");

        var ownerClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(ownerClient, ownerSession.AccessToken);
        var outsiderClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(outsiderClient, outsiderSession.AccessToken);
        var projAdminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(projAdminClient, projectAdminOnlySession.AccessToken);

        var ownerWsId = (await ownerClient.GetFromJsonAsync<JsonElement>("/api/workspaces"))
            .EnumerateArray().First(w => w.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();
        var outsiderWsId = (await outsiderClient.GetFromJsonAsync<JsonElement>("/api/workspaces"))
            .EnumerateArray().First(w => w.GetProperty("isDefault").GetBoolean()).GetProperty("id").GetGuid();

        ownerClient.DefaultRequestHeaders.Add("X-Workspace-Id", ownerWsId.ToString());
        projAdminClient.DefaultRequestHeaders.Add("X-Workspace-Id", ownerWsId.ToString());
        // outsiderClient 停留在自己的个人工作区
        outsiderClient.DefaultRequestHeaders.Add("X-Workspace-Id", outsiderWsId.ToString());

        // 1. 精确用户查找：支持用户名与邮箱精确匹配，禁止模糊/通配符枚举
        var byUsername = await ownerClient.GetAsync("/api/principals/lookup?q=INVITEE_USER");
        Assert.Equal(HttpStatusCode.OK, byUsername.StatusCode);
        var lookupPayload = await byUsername.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(outsiderSession.PrincipalId, lookupPayload.GetProperty("principalId").GetGuid());

        var byAtUsername = await ownerClient.GetAsync("/api/principals/lookup?q=@INVITEE_USER");
        Assert.Equal(HttpStatusCode.OK, byAtUsername.StatusCode);
        Assert.Equal(
            outsiderSession.PrincipalId,
            (await byAtUsername.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("principalId").GetGuid());

        var byPrincipalId = await ownerClient.GetAsync($"/api/principals/lookup?q={outsiderSession.PrincipalId}");
        Assert.Equal(HttpStatusCode.OK, byPrincipalId.StatusCode);
        Assert.Equal(
            outsiderSession.PrincipalId,
            (await byPrincipalId.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("principalId").GetGuid());

        var byEmail = await ownerClient.GetAsync("/api/principals/lookup?q=invitee_user@noa.test");
        Assert.Equal(HttpStatusCode.OK, byEmail.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.GetAsync("/api/principals/lookup?q=invitee")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.GetAsync("/api/principals/lookup?q=@")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.GetAsync("/api/principals/lookup?q=%25")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerClient.GetAsync("/api/principals/lookup?q=")).StatusCode);

        // 2. 创建项目与跨空间任务
        var sharedProjRes = await ownerClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Noa Atlas",
            keyPrefix = "SHRD",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, sharedProjRes.StatusCode);
        var sharedProjId = (await sharedProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 把 proj_admin_only 以 Workspace Member + Project Admin 身份加入（非 Workspace Admin）
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/workspaces/{ownerWsId}/members/{projectAdminOnlySession.PrincipalId}", new { role = "Member" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/projects/{sharedProjId}/acl", new
        {
            principalId = projectAdminOnlySession.PrincipalId,
            role = "Admin"
        })).StatusCode);

        // 3. 一步授权边界：
        // - 未传 autoAddWorkspaceGuest -> 400
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync($"/api/projects/{sharedProjId}/acl", new
        {
            principalId = outsiderSession.PrincipalId,
            role = "Member"
        })).StatusCode);

        // - 普通 Project Admin 传 autoAddWorkspaceGuest=true -> 403
        Assert.Equal(HttpStatusCode.Forbidden, (await projAdminClient.PutAsJsonAsync($"/api/projects/{sharedProjId}/acl", new
        {
            principalId = outsiderSession.PrincipalId,
            role = "Member",
            autoAddWorkspaceGuest = true
        })).StatusCode);

        // - Workspace Owner/Admin 传 autoAddWorkspaceGuest=true -> 200 并自动补挂 Guest
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.PutAsJsonAsync($"/api/projects/{sharedProjId}/acl", new
        {
            principalId = outsiderSession.PrincipalId,
            role = "Member",
            autoAddWorkspaceGuest = true
        })).StatusCode);

        // 4. 跨空间短 ID 解析与 WorkspaceId 返回
        var ownerTaskRes = await ownerClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = sharedProjId,
            title = "Cross-workspace link task"
        });
        Assert.Equal(HttpStatusCode.OK, ownerTaskRes.StatusCode);
        var ownerTaskJson = await ownerTaskRes.Content.ReadFromJsonAsync<JsonElement>();
        var shortKey = ownerTaskJson.GetProperty("shortKey").GetString()!;
        Assert.Equal(ownerWsId, ownerTaskJson.GetProperty("workspaceId").GetGuid());

        // outsiderClient 当前 Header 是 outsiderWsId，依然能唯一解析 SHRD-1 并拿到 ownerWsId
        var resolvedCrossWs = await outsiderClient.GetAsync($"/api/tasks/{shortKey}");
        Assert.Equal(HttpStatusCode.OK, resolvedCrossWs.StatusCode);
        var resolvedJson = await resolvedCrossWs.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ownerWsId, resolvedJson.GetProperty("workspaceId").GetGuid());

        // 若 outsider 在自己的工作区也建一个同前缀 SHRD 的项目与任务，跨空间无歧义回退应返回 409
        var outsiderDupProjRes = await outsiderClient.PostAsJsonAsync("/api/projects", new
        {
            name = "Local Dup",
            keyPrefix = "SHRD",
            visibility = "Private"
        });
        Assert.Equal(HttpStatusCode.Created, outsiderDupProjRes.StatusCode);
        var outsiderDupProjId = (await outsiderDupProjRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await outsiderClient.PostAsJsonAsync("/api/tasks", new
        {
            projectId = outsiderDupProjId,
            title = "Local SHRD-1"
        })).StatusCode);

        // 在本地已有 SHRD-1 时，请求偏好本地空间会优先命中本地；清空 Header 后跨空间同名应报 409
        var noHeaderClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(noHeaderClient, outsiderSession.AccessToken);
        // 去掉默认空间干扰：用新建第二个空间且无 SHRD 作为 preferred，验证跨空间歧义 409
        var thirdWsRes = await outsiderClient.PostAsJsonAsync("/api/workspaces", new { name = "Empty WS" });
        var thirdWsId = (await thirdWsRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        noHeaderClient.DefaultRequestHeaders.Add("X-Workspace-Id", thirdWsId.ToString());
        Assert.Equal(HttpStatusCode.Conflict, (await noHeaderClient.GetAsync($"/api/tasks/{shortKey}")).StatusCode);

        // 5. 跨空间星标项目摘要：星标后可见，撤销授权后自动排除
        Assert.Equal(HttpStatusCode.OK, (await outsiderClient.PutAsync($"/api/projects/{sharedProjId}/star", null)).StatusCode);
        var starredBefore = await outsiderClient.GetFromJsonAsync<JsonElement>("/api/projects/starred");
        Assert.Contains(starredBefore.EnumerateArray(), p =>
            p.GetProperty("id").GetGuid() == sharedProjId &&
            p.GetProperty("workspaceId").GetGuid() == ownerWsId &&
            p.GetProperty("workspaceRole").GetString() == "Guest");

        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteAsync($"/api/projects/{sharedProjId}/acl/{outsiderSession.PrincipalId}")).StatusCode);
        var starredAfter = await outsiderClient.GetFromJsonAsync<JsonElement>("/api/projects/starred");
        Assert.DoesNotContain(starredAfter.EnumerateArray(), p => p.GetProperty("id").GetGuid() == sharedProjId);
    }
}
