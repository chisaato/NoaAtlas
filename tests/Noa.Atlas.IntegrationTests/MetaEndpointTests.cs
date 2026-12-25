using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Features.Meta;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class MetaEndpointTests
{
    [Fact]
    public async Task GetMeta_IsAnonymous_AndApiResponsesIncludeVersionHeaders()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory();

        var anonClient = factory.CreateApiClient();
        var metaRes = await anonClient.GetAsync("/api/meta");
        Assert.Equal(HttpStatusCode.OK, metaRes.StatusCode);

        Assert.True(metaRes.Headers.TryGetValues(ServerMeta.ApiVersionHeader, out var apiVersions));
        Assert.Equal(ServerMeta.CurrentApiVersion.ToString(), apiVersions.Single());
        Assert.True(metaRes.Headers.TryGetValues(ServerMeta.ServerVersionHeader, out var serverVersions));
        Assert.False(string.IsNullOrWhiteSpace(serverVersions.Single()));

        var body = await metaRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Noa.Atlas", body.GetProperty("service").GetString());
        Assert.Equal(ServerMeta.CurrentApiVersion, body.GetProperty("apiVersion").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("version").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("minCliVersion").GetString()));

        var caps = body.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()).ToHashSet();
        Assert.Contains("links.extensible", caps);
        Assert.Contains("links.dag_cross_type", caps);
        Assert.Contains("jql.linked_issues_directional", caps);
        Assert.Contains("starmap.constellation", caps);
        Assert.Contains("tasks.parent_key", caps);
        Assert.Contains("workspaces", caps);

        // 未登录访问受保护端点时也应带版本响应头（便于 CLI 诊断与降级识别）
        var meRes = await anonClient.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meRes.StatusCode);
        Assert.True(meRes.Headers.TryGetValues(ServerMeta.ApiVersionHeader, out var meApiVersions));
        Assert.Equal(ServerMeta.CurrentApiVersion.ToString(), meApiVersions.Single());
    }
}
