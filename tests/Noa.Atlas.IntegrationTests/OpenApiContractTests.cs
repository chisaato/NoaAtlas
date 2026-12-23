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
        Assert.True(paths.ContainsKey("/api/me"), "缺少 /api/me 路径");
        Assert.True(paths.ContainsKey("/api/projects"), "缺少 /api/projects 路径");
        Assert.True(paths.ContainsKey("/api/projects/{id}"), "缺少 /api/projects/{id} 路径");
        Assert.True(paths.ContainsKey("/api/workflows"), "缺少 /api/workflows 路径");

        // 验证核心接口 operationId
        Assert.Equal("getMe", paths["/api/me"]?["get"]?["operationId"]?.GetValue<string>());
        Assert.Equal("listProjects", paths["/api/projects"]?["get"]?["operationId"]?.GetValue<string>());
        Assert.Equal("createProject", paths["/api/projects"]?["post"]?["operationId"]?.GetValue<string>());
        Assert.Equal("updateProject", paths["/api/projects/{id}"]?["patch"]?["operationId"]?.GetValue<string>());
        Assert.Equal("listWorkflows", paths["/api/workflows"]?["get"]?["operationId"]?.GetValue<string>());

        var schemas = doc["components"]?["schemas"]?.AsObject()
            ?? throw new InvalidOperationException("缺少 components.schemas 节点。");

        // 验证统一错误响应 DTO 保持 code/error 字段
        Assert.True(schemas.ContainsKey("ApiErrorResponse"), "缺少 ApiErrorResponse schema");
        var errorProps = schemas["ApiErrorResponse"]?["properties"]?.AsObject();
        Assert.NotNull(errorProps);
        Assert.True(errorProps.ContainsKey("code"), "ApiErrorResponse 缺少 code 属性");
        Assert.True(errorProps.ContainsKey("error"), "ApiErrorResponse 缺少 error 属性");

        // 验证整数字段不会被 .NET 10 AllowReadingFromString 导出为 anyOf [integer, string]
        var taskCountSchema = schemas["ProjectResponse"]?["properties"]?["taskCount"]?.AsObject();
        Assert.NotNull(taskCountSchema);
        Assert.Equal("integer", taskCountSchema["type"]?.GetValue<string>());
        Assert.Null(taskCountSchema["anyOf"]);

        // 验证枚举按字符串 schema 输出，与 JsonStringEnumConverter 一致
        foreach (var enumName in new[] { "PrincipalKind", "ProjectVisibility", "StateCategory" })
        {
            Assert.True(schemas.ContainsKey(enumName), $"缺少枚举 schema: {enumName}");
            var enumSchema = schemas[enumName]!.AsObject();
            Assert.Equal("string", enumSchema["type"]?.GetValue<string>());
            var values = enumSchema["enum"]?.AsArray();
            Assert.NotNull(values);
            Assert.NotEmpty(values);
            Assert.All(values, v => Assert.Equal(JsonValueKind.String, v!.GetValueKind()));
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
