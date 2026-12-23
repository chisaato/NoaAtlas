using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed record TestSession(
    string AccessToken,
    DateTimeOffset AccessExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt,
    Guid PrincipalId,
    string Username,
    bool IsInstanceAdmin,
    bool HasPassword);

public static class AuthTestHelpers
{
    public static async Task<TestSession> LoginAsync(
        HttpClient client,
        string login = AtlasWebApplicationFactory.AdminUsername,
        string password = AtlasWebApplicationFactory.AdminPassword)
    {
        var res = await client.PostAsJsonAsync("/api/auth/login", new { login, password });
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"登录失败: {(int)res.StatusCode} {body}");
        return ParseSession(body);
    }

    public static TestSession ParseSession(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var user = root.GetProperty("user");
        return new TestSession(
            root.GetProperty("accessToken").GetString()!,
            root.GetProperty("accessExpiresAt").GetDateTimeOffset(),
            root.GetProperty("refreshToken").GetString()!,
            root.GetProperty("refreshExpiresAt").GetDateTimeOffset(),
            user.GetProperty("principalId").GetGuid(),
            user.GetProperty("username").GetString()!,
            user.GetProperty("isInstanceAdmin").GetBoolean(),
            user.GetProperty("hasPassword").GetBoolean());
    }

    public static void SetBearer(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public static async Task<(string CallbackLocation, string State)> RunOidcLoginRoundtripAsync(
        HttpClient client,
        AtlasTestFixture fixture,
        string providerKey,
        StubOidcIdentity identity,
        string? returnUrl = null)
    {
        var targetReturn = returnUrl ?? $"{AtlasWebApplicationFactory.FrontendOrigin}/auth/oidc/callback";
        var startRes = await client.GetAsync(
            $"/api/auth/oidc/{providerKey}/login?returnUrl={Uri.EscapeDataString(targetReturn)}");
        Assert.Equal(HttpStatusCode.Redirect, startRes.StatusCode);

        var authorizeUrl = startRes.Headers.Location!.ToString();
        var authQuery = QueryHelpers.ParseQuery(new Uri(authorizeUrl).Query);
        var state = authQuery["state"].ToString();
        Assert.Equal("S256", authQuery["code_challenge_method"].ToString());

        var authCode = fixture.OidcServer.IssueAuthorizationCode(providerKey, authorizeUrl, identity);
        var cbRes = await client.GetAsync(
            $"/api/auth/oidc/{providerKey}/callback?code={Uri.EscapeDataString(authCode)}&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, cbRes.StatusCode);
        return (cbRes.Headers.Location!.ToString(), state);
    }

    public static async Task<string> ExtractCallbackCodeAsync(string location)
    {
        var uri = new Uri(location);
        var query = QueryHelpers.ParseQuery(uri.Query);
        var code = query["code"].ToString();
        await Task.CompletedTask;
        Assert.False(string.IsNullOrWhiteSpace(code), $"回调地址缺少 code: {location}");
        Assert.DoesNotContain("access_token", location, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refresh_token", location, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ticket", location, StringComparison.OrdinalIgnoreCase);
        return code;
    }

    public static string? ExtractCallbackError(string location)
    {
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        var err = query["error"].ToString();
        return string.IsNullOrWhiteSpace(err) ? null : err;
    }

    public static async Task<int> CountImplicitProjectsAsync(AtlasWebApplicationFactory factory, Guid ownerId)
    {
        using var scope = factory.Services.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        var connStr = config.GetSection("ConnectionStrings:Default").Value!;
        await using var conn = new Npgsql.NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*)::int FROM issues.projects WHERE owner_principal_id = @owner AND is_implicit = true";
        cmd.Parameters.AddWithValue("owner", ownerId);
        return (int)(await cmd.ExecuteScalarAsync() ?? 0);
    }
}
