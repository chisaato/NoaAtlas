using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class OpenApiContractTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Noa.Atlas.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("未找到包含 Noa.Atlas.slnx 的仓库根目录。");
    }

    private sealed class DatabaseFreeFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["OpenApi:ExportOnly"] = "true",
                    ["ConnectionStrings:Default"] = "Host=127.0.0.1;Port=1;Database=unused_no_db;Username=unused;Password=unused",
                    ["Auth:Jwt:KeyDirectory"] = Path.Combine(Path.GetTempPath(), $"noa-atlas-openapi-keys-{Guid.CreateVersion7():N}"),
                    ["Auth:DevMock:Enabled"] = "false",
                    ["Auth:BootstrapAdmin:Enabled"] = "false"
                });
            });
        }
    }

    [Fact]
    public async Task Export_Returns_Valid_OpenApi30_Document_With_Core_Typed_Endpoints_Without_Database()
    {
        await using var factory = new DatabaseFreeFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");
        var raw = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode, $"获取 /openapi/v1.json 失败: {(int)response.StatusCode} {raw}");

        var doc = JsonNode.Parse(raw)?.AsObject()
            ?? throw new InvalidOperationException("OpenAPI JSON 解析失败。");

        // 显式锁定 OpenAPI 3.0.x
        var openApiVersion = doc["openapi"]?.GetValue<string>();
        Assert.NotNull(openApiVersion);
        Assert.StartsWith("3.0.", openApiVersion, StringComparison.Ordinal);

        var paths = doc["paths"]?.AsObject()
            ?? throw new InvalidOperationException("缺少 paths 节点。");

        // 验证 OrchardCore 模块化 API Controller 正确出现在 OpenAPI 文档中
        var expectedOperations = new (string Path, string Method, string OperationId)[]
        {
            ("/api/me", "get", "getMe"),
            ("/api/principals", "get", "listPrincipals"),
            ("/api/principals/agents", "post", "createAgent"),
            ("/api/tokens", "get", "listTokens"),
            ("/api/tokens", "post", "createToken"),
            ("/api/tokens/{id}", "delete", "revokeToken"),
            ("/api/projects", "get", "listProjects"),
            ("/api/projects", "post", "createProject"),
            ("/api/projects/{id}", "patch", "updateProject"),
            ("/api/projects/{id}/acl", "get", "listProjectAcl"),
            ("/api/projects/{id}/acl", "put", "upsertProjectAcl"),
            ("/api/projects/{id}/acl/{principalId}", "delete", "deleteProjectAcl"),
            ("/api/projects/{id}/star", "put", "starProject"),
            ("/api/projects/{id}/star", "delete", "unstarProject"),
            ("/api/workflows", "get", "listWorkflows"),
            ("/api/tasks", "get", "listTasks"),
            ("/api/tasks", "post", "createTask"),
            ("/api/tasks/suggest", "get", "suggestTasks"),
            ("/api/tasks/{idOrKey}", "get", "getTask"),
            ("/api/tasks/{idOrKey}", "patch", "updateTask"),
            ("/api/tasks/{idOrKey}", "delete", "deleteTask"),
            ("/api/tasks/{idOrKey}/activities", "get", "listTaskActivities"),
            ("/api/tasks/{idOrKey}/activities", "post", "addTaskComment"),
            ("/api/tasks/{idOrKey}/links", "post", "addTaskLink"),
            ("/api/tasks/{idOrKey}/links", "delete", "removeTaskLink"),
            ("/api/tasks/{idOrKey}/projects/{projectId}", "post", "mountTaskProject"),
            ("/api/tasks/{idOrKey}/projects/{projectId}", "delete", "unmountTaskProject"),
            ("/api/cycles", "get", "listCycles"),
            ("/api/cycles", "post", "createCycle"),
            ("/api/cycles/{cycleId}/tasks", "post", "addTaskToCycle"),
            ("/api/cycles/{cycleId}/tasks/{idOrKey}", "delete", "removeTaskFromCycle"),
            ("/api/jql/schema", "get", "getJqlSchema"),
            ("/api/jql/validate", "post", "validateJql"),
            ("/api/labels", "get", "listLabels"),
            ("/api/labels", "post", "createLabel"),
            ("/api/labels/{id}", "patch", "updateLabel"),
            ("/api/labels/{id}", "delete", "deleteLabel"),
            ("/api/views", "get", "listViews"),
            ("/api/views", "post", "createView"),
            ("/api/views/{id}", "delete", "deleteView"),
            // AuthSessionController
            ("/api/auth/config", "get", "getAuthConfig"),
            ("/api/auth/login", "post", "loginSession"),
            ("/api/auth/register", "post", "registerAccount"),
            ("/api/auth/refresh", "post", "refreshSession"),
            ("/api/auth/logout", "post", "logoutSession"),
            ("/api/auth/logout-all", "post", "logoutAllSessions"),
            ("/api/auth/sessions", "get", "listAuthSessions"),
            ("/api/auth/sessions/{familyId}", "delete", "revokeAuthSession"),
            ("/api/auth/password", "post", "updatePassword"),
            // OidcController
            ("/api/auth/oidc/{provider}/login", "get", "startOidcLogin"),
            ("/api/auth/oidc/{provider}/link/start", "post", "startOidcLink"),
            ("/api/auth/oidc/{provider}/callback", "get", "oidcCallback"),
            ("/api/auth/oidc/exchange", "post", "exchangeOidcCode"),
            ("/api/auth/oidc/link-existing", "post", "linkExistingAccountWithOidc"),
            ("/api/auth/oidc/create-user", "post", "createUserFromOidc"),
            ("/api/auth/identities", "get", "listExternalIdentities"),
            ("/api/auth/identities/{id}", "delete", "unlinkExternalIdentity"),
            // AdminController
            ("/api/admin/settings", "get", "getAdminSettings"),
            ("/api/admin/settings", "patch", "updateAdminSettings"),
            ("/api/admin/users", "get", "listAdminUsers"),
            ("/api/admin/users", "post", "createAdminUser"),
            ("/api/admin/users/{principalId}", "patch", "updateAdminUser"),
            ("/api/admin/invites", "get", "listAdminInvites"),
            ("/api/admin/invites", "post", "createAdminInvite"),
            ("/api/admin/invites/{id}", "delete", "revokeAdminInvite"),
            // StarMapController & TaskLinkTypesController
            ("/api/starmap", "get", "getStarMapConstellation"),
            ("/api/starmap/overview/refresh", "post", "refreshStarMapOverview"),
            ("/api/link-types", "get", "listLinkTypes"),
            ("/api/admin/link-types/templates", "get", "listAdminLinkTypeTemplates"),
            ("/api/admin/link-types/apply-template", "post", "applyAdminLinkTypeTemplate"),
            ("/api/admin/link-types", "post", "createAdminLinkType"),
            ("/api/admin/link-types/{id}", "patch", "updateAdminLinkType"),
            ("/api/admin/link-types/{id}", "delete", "deleteAdminLinkType"),
            // WorkspacesController
            ("/api/workspaces", "get", "listWorkspaces"),
            ("/api/workspaces", "post", "createWorkspace"),
            ("/api/workspaces/{id}", "get", "getWorkspace"),
            ("/api/workspaces/{id}", "patch", "updateWorkspace"),
            ("/api/workspaces/{id}", "delete", "deleteWorkspace"),
            ("/api/workspaces/{id}/default", "put", "setDefaultWorkspace"),
            ("/api/workspaces/{id}/members", "get", "listWorkspaceMembers"),
            ("/api/workspaces/{id}/members/{principalId}", "put", "upsertWorkspaceMember"),
            ("/api/workspaces/{id}/members/{principalId}", "delete", "removeWorkspaceMember"),
            // AttachmentsController
            ("/api/attachments", "post", "uploadAttachment"),
            ("/api/attachments", "get", "listAttachments"),
            ("/api/attachments/{id}", "get", "downloadAttachment"),
            ("/api/attachments/{id}", "delete", "deleteAttachment")
        };

        foreach (var (path, method, expectedOpId) in expectedOperations)
        {
            Assert.True(paths.ContainsKey(path), $"缺少路径: {path}");
            var op = paths[path]?[method]?.AsObject();
            Assert.NotNull(op);
            Assert.Equal(expectedOpId, op["operationId"]?.GetValue<string>());
        }

        var schemas = doc["components"]?["schemas"]?.AsObject()
            ?? throw new InvalidOperationException("缺少 components.schemas 节点。");

        // 验证统一错误响应 DTO 保持 code/error 字段
        Assert.True(schemas.ContainsKey("ApiErrorResponse"), "缺少 ApiErrorResponse schema");
        var errorProps = schemas["ApiErrorResponse"]?["properties"]?.AsObject();
        Assert.NotNull(errorProps);
        Assert.True(errorProps.ContainsKey("code"), "ApiErrorResponse 缺少 code 属性");
        Assert.True(errorProps.ContainsKey("error"), "ApiErrorResponse 缺少 error 属性");

        // 验证核心强类型响应 schema 存在且无空 object 退化
        var expectedSchemas = new[]
        {
            "TaskListPageResponse",
            "TaskActivityPageResponse",
            "TaskListItemResponse",
            "TaskDetailResponse",
            "TaskContentConflictResponse",
            "TaskChildSummaryResponse",
            "TaskLinkDetailResponse",
            "TaskActivityResponse",
            "TaskCommentResponse",
            "TaskLinkResponse",
            "TaskLabelResponse",
            "TaskLabelBadgeDto",
            "LabelSetResponse",
            "WorkflowResponse",
            "WorkflowTransitionResponse",
            "WorkflowStateInUseConflictResponse",
            "ProjectWorkflowMigrationPreviewResponse",
            "ProjectLabelSetMigrationPreviewResponse",
            "JqlSchemaResponse",
            "JqlFieldSchemaDto",
            "JqlErrorResponse",
            "CycleResponse",
            "SavedViewResponse",
            "JqlValidationResponse",
            "JqlValidationErrorResponse",
            "SavedViewJqlErrorResponse",
            "PrincipalItemResponse",
            "AgentPrincipalResponse",
            "ApiTokenItemResponse",
            "CreatedApiTokenResponse",
            "AuthConfigResponse",
            "OidcProviderSummaryDto",
            "AuthSessionResponse",
            "ActiveSessionDto",
            "UpdatePasswordResponse",
            "OidcLinkStartResponse",
            "OidcExchangeResponse",
            "ExternalIdentityItemDto",
            "ExternalIdentityListResponse",
            "AdminSettingsResponse",
            "ConfiguredOidcProviderDto",
            "AdminUserListItemResponse",
            "AdminCreatedUserResponse",
            "AdminUpdatedUserResponse",
            "AdminInviteItemResponse",
            "AdminCreatedInviteResponse",
            "StarMapConstellationResponse",
            "StarMapSnapshotStatusResponse",
            "StarMapNodeResponse",
            "StarMapEdgeResponse",
            "TaskLinkTypeResponse",
            "TaskLinkTypeTemplateResponse",
            "TaskLinkTypeTemplateEntryResponse",
            "ProjectAclItemResponse",
            "ProjectAclUpsertResponse",
            "WorkspaceResponse",
            "WorkspaceMemberResponse",
            "AttachmentResponse"
        };
        foreach (var schemaName in expectedSchemas)
        {
            Assert.True(schemas.ContainsKey(schemaName), $"缺少 schema: {schemaName}");
            var props = schemas[schemaName]?["properties"]?.AsObject();
            Assert.NotNull(props);
            Assert.NotEmpty(props);
        }

        // 验证关键 200/201 响应均引用强类型 schema 而非空/any
        Assert.Equal("#/components/schemas/TaskListPageResponse",
            paths["/api/tasks"]?["get"]?["responses"]?["200"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());
        Assert.Equal("#/components/schemas/TaskActivityPageResponse",
            paths["/api/tasks/{idOrKey}/activities"]?["get"]?["responses"]?["200"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());
        Assert.Equal("#/components/schemas/TaskDetailResponse",
            paths["/api/tasks/{idOrKey}"]?["get"]?["responses"]?["200"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());
        Assert.Equal("#/components/schemas/CycleResponse",
            paths["/api/cycles"]?["post"]?["responses"]?["201"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());
        Assert.Equal("#/components/schemas/SavedViewResponse",
            paths["/api/views"]?["post"]?["responses"]?["201"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());
        Assert.Equal("#/components/schemas/CreatedApiTokenResponse",
            paths["/api/tokens"]?["post"]?["responses"]?["201"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());
        Assert.Equal("#/components/schemas/StarMapSnapshotStatusResponse",
            paths["/api/starmap/overview/refresh"]?["post"]?["responses"]?["202"]?["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>());

        // 验证整数字段不会被 .NET 10 AllowReadingFromString 导出为 anyOf [integer, string]
        var taskCountSchema = schemas["ProjectResponse"]?["properties"]?["taskCount"]?.AsObject();
        Assert.NotNull(taskCountSchema);
        Assert.Equal("integer", taskCountSchema["type"]?.GetValue<string>());
        Assert.Null(taskCountSchema["anyOf"]);

        var taskNumberSchema = schemas["TaskListItemResponse"]?["properties"]?["number"]?.AsObject();
        Assert.NotNull(taskNumberSchema);
        Assert.Equal("integer", taskNumberSchema["type"]?.GetValue<string>());
        Assert.Null(taskNumberSchema["anyOf"]);

        // 验证枚举按字符串 schema 输出，与 JsonStringEnumConverter 一致
        foreach (var enumName in new[]
        {
            "PrincipalKind",
            "PrincipalType",
            "ProjectVisibility",
            "StateCategory",
            "TaskPriority",
            "TaskResolution",
            "TaskLinkType",
            "TaskLinkSemantics",
            "TaskLinkDirection",
            "ViewDisplayType",
            "StarMapSnapshotStatus",
            "WorkspaceRole",
            "SignupPolicy"
        })
        {
            Assert.True(schemas.ContainsKey(enumName), $"缺少枚举 schema: {enumName}");
            var enumSchema = schemas[enumName]!.AsObject();
            Assert.Equal("string", enumSchema["type"]?.GetValue<string>());
            var values = enumSchema["enum"]?.AsArray();
            Assert.NotNull(values);
            Assert.NotEmpty(values);
            Assert.All(values, v => Assert.Equal(JsonValueKind.String, v!.GetValueKind()));
        }

        // 验证所有 JSON API 路径（/api/ 前缀）的 200/201 响应（除 204/302 外）均有非空强类型 schema 引用，无空 {} 匿名对象退化
        foreach (var pathEntry in paths)
        {
            if (!pathEntry.Key.StartsWith("/api/", StringComparison.Ordinal)) continue;
            if (pathEntry.Value is not JsonObject pathItem) continue;
            foreach (var opEntry in pathItem)
            {
                if (opEntry.Value is not JsonObject opObj) continue;
                var opId = opObj["operationId"]?.GetValue<string>();
                Assert.False(string.IsNullOrWhiteSpace(opId), $"{opEntry.Key.ToUpperInvariant()} {pathEntry.Key} 缺少 operationId");

                var responses = opObj["responses"]?.AsObject();
                Assert.NotNull(responses);

                foreach (var statusCode in new[] { "200", "201" })
                {
                    if (!responses.TryGetPropertyValue(statusCode, out var respNode) || respNode is not JsonObject respObj)
                    {
                        continue;
                    }

                    // 二进制附件下载端点不返回 JSON 对象
                    if (string.Equals(opId, "downloadAttachment", StringComparison.Ordinal) && statusCode == "200")
                    {
                        var binSchema = respObj["content"]?["application/octet-stream"]?["schema"]?.AsObject();
                        Assert.True(binSchema is not null && binSchema["format"]?.GetValue<string>() == "binary",
                            "GET /api/attachments/{id} (200) 应声明 application/octet-stream binary schema");
                        continue;
                    }

                    var jsonContent = respObj["content"]?["application/json"]?.AsObject();
                    Assert.True(jsonContent is not null, $"{opEntry.Key.ToUpperInvariant()} {pathEntry.Key} ({statusCode}) 缺少 application/json content");

                    var schemaObj = jsonContent["schema"]?.AsObject();
                    Assert.True(schemaObj is not null && schemaObj.Count > 0, $"{opEntry.Key.ToUpperInvariant()} {pathEntry.Key} ({statusCode}) 返回空 schema");

                    var refPath = schemaObj["$ref"]?.GetValue<string>()
                        ?? (schemaObj["type"]?.GetValue<string>() == "array"
                            ? schemaObj["items"]?["$ref"]?.GetValue<string>()
                            : null);

                    Assert.True(
                        !string.IsNullOrWhiteSpace(refPath) && refPath.StartsWith("#/components/schemas/", StringComparison.Ordinal),
                        $"{opEntry.Key.ToUpperInvariant()} {pathEntry.Key} ({statusCode}) 未使用强类型 schema $ref: {schemaObj.ToJsonString()}");

                    var schemaName = refPath["#/components/schemas/".Length..];
                    Assert.True(schemas.ContainsKey(schemaName), $"{opEntry.Key.ToUpperInvariant()} {pathEntry.Key} ({statusCode}) 引用的 schema 不存在: {schemaName}");
                    var targetProps = schemas[schemaName]?["properties"]?.AsObject();
                    Assert.True(targetProps is not null && targetProps.Count > 0, $"schema {schemaName} 没有属性（疑似空 object 退化）");
                }
            }
        }
    }

    [Fact]
    public async Task Exported_OpenApi_Document_Matches_Committed_Snapshot()
    {
        var snapshotPath = Path.Combine(FindRepoRoot(), "docs", "api", "openapi.json");
        Assert.True(File.Exists(snapshotPath), $"缺少契约快照文件: {snapshotPath}");

        await using var factory = new DatabaseFreeFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        var runtimeJson = await response.Content.ReadAsStringAsync();

        var snapshotJson = await File.ReadAllTextAsync(snapshotPath);
        var runtimeNode = JsonNode.Parse(runtimeJson);
        var snapshotNode = JsonNode.Parse(snapshotJson);

        var diff = FindFirstDiff("$", snapshotNode, runtimeNode);
        Assert.True(
            diff is null,
            $"运行时导出的 OpenAPI 文档与 docs/api/openapi.json 不一致（{diff}），请运行 --export-openapi docs/api/openapi.json 更新快照。");
    }

    private static string? FindFirstDiff(string path, JsonNode? expected, JsonNode? actual)
    {
        if (expected is null && actual is null) return null;
        if (expected is null || actual is null) return $"{path}: expected={expected?.ToJsonString()}, actual={actual?.ToJsonString()}";
        if (expected.GetType() != actual.GetType()) return $"{path}: type mismatch {expected.GetType().Name} vs {actual.GetType().Name}";

        if (expected is JsonObject eo && actual is JsonObject ao)
        {
            var keys = eo.Select(k => k.Key).Union(ao.Select(k => k.Key)).OrderBy(k => k, StringComparer.Ordinal);
            foreach (var key in keys)
            {
                if (!eo.ContainsKey(key)) return $"{path}.{key}: missing in snapshot";
                if (!ao.ContainsKey(key)) return $"{path}.{key}: missing in runtime";
                var childDiff = FindFirstDiff($"{path}.{key}", eo[key], ao[key]);
                if (childDiff is not null) return childDiff;
            }
            return null;
        }

        if (expected is JsonArray ea && actual is JsonArray aa)
        {
            if (ea.Count != aa.Count) return $"{path}: array length {ea.Count} vs {aa.Count}";
            for (var i = 0; i < ea.Count; i++)
            {
                var childDiff = FindFirstDiff($"{path}[{i}]", ea[i], aa[i]);
                if (childDiff is not null) return childDiff;
            }
            return null;
        }

        return string.Equals(expected.ToJsonString(), actual.ToJsonString(), StringComparison.Ordinal)
            ? null
            : $"{path}: expected={expected.ToJsonString()}, actual={actual.ToJsonString()}";
    }
}
