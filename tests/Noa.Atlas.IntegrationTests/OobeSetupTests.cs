using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class OobeSetupTests
{
    private static readonly Dictionary<string, string?> CleanProductionConfig = new()
    {
        ["Database:SeedDemoData"] = "false"
    };

    [Fact]
    public async Task EmptyDatabase_ReportsNeedsSetup_AndBlocksRegisterAndOidcCreateBypass()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(
            environment: "Production",
            extraConfig: CleanProductionConfig,
            enableBootstrapAdmin: false);

        var anon = factory.CreateApiClient();

        var config = await anon.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.True(config.GetProperty("needsSetup").GetBoolean());
        Assert.False(config.GetProperty("setupTokenRequired").GetBoolean());

        var regRes = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            username = "bypass",
            displayName = "Bypass User",
            email = "bypass@noa.test",
            password = "BypassPassword!123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, regRes.StatusCode);
        var regBody = await regRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("setup_required", regBody.GetProperty("code").GetString());

        var oidcCreateRes = await anon.PostAsJsonAsync("/api/auth/oidc/create-user", new
        {
            ticket = "fake-ticket-value",
            username = "oidc_bypass",
            displayName = "OIDC Bypass",
            email = "oidc_bypass@noa.test",
            inviteCode = (string?)null
        });
        Assert.Equal(HttpStatusCode.Forbidden, oidcCreateRes.StatusCode);
        var oidcBody = await oidcCreateRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("setup_required", oidcBody.GetProperty("code").GetString());
    }

    [Fact]
    public async Task SetupToken_ProtectsOobeEndpoint_WithoutLeakingPlaintext()
    {
        const string setupSecret = "super-secret-oobe-token-2026";
        var extra = new Dictionary<string, string?>
        {
            ["Database:SeedDemoData"] = "false",
            ["Auth:SetupToken"] = setupSecret
        };

        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(
            environment: "Production",
            extraConfig: extra,
            enableBootstrapAdmin: false);

        var anon = factory.CreateApiClient();

        var configRaw = await anon.GetStringAsync("/api/auth/config");
        Assert.DoesNotContain(setupSecret, configRaw, StringComparison.Ordinal);
        var configJson = JsonDocument.Parse(configRaw).RootElement;
        Assert.True(configJson.GetProperty("needsSetup").GetBoolean());
        Assert.True(configJson.GetProperty("setupTokenRequired").GetBoolean());

        var missingTokenRes = await anon.PostAsJsonAsync("/api/auth/setup", new
        {
            username = "owner",
            displayName = "Owner",
            email = "owner@noa.test",
            password = "OwnerPassword!2026"
        });
        Assert.Equal(HttpStatusCode.Forbidden, missingTokenRes.StatusCode);
        var missingBody = await missingTokenRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_setup_token", missingBody.GetProperty("code").GetString());

        var wrongTokenRes = await anon.PostAsJsonAsync("/api/auth/setup", new
        {
            username = "owner",
            displayName = "Owner",
            email = "owner@noa.test",
            password = "OwnerPassword!2026",
            setupToken = "wrong-token"
        });
        Assert.Equal(HttpStatusCode.Forbidden, wrongTokenRes.StatusCode);

        var validRes = await anon.PostAsJsonAsync("/api/auth/setup", new
        {
            username = "owner",
            displayName = "Owner",
            email = "owner@noa.test",
            password = "OwnerPassword!2026",
            setupToken = setupSecret
        });
        Assert.Equal(HttpStatusCode.Created, validRes.StatusCode);

        var afterConfig = await anon.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(afterConfig.GetProperty("needsSetup").GetBoolean());
        Assert.False(afterConfig.GetProperty("setupTokenRequired").GetBoolean());
    }

    [Fact]
    public async Task CompleteSetup_CreatesAdminCustomWorkspaceScratchpadAndPolicies()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(
            environment: "Production",
            extraConfig: CleanProductionConfig,
            enableBootstrapAdmin: false);

        var anon = factory.CreateApiClient();

        var setupRes = await anon.PostAsJsonAsync("/api/auth/setup", new
        {
            username = "FirstAdmin",
            displayName = "First Admin",
            email = "FirstAdmin@noa.test",
            password = "StrongPassword!2026",
            workspaceName = "Acme Team",
            workspaceSlug = "acme-team",
            allowLocalRegistration = true,
            allowOidcCreateUser = true
        });
        Assert.Equal(HttpStatusCode.Created, setupRes.StatusCode);
        var session = await setupRes.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = session.GetProperty("accessToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.Equal("firstadmin", session.GetProperty("user").GetProperty("username").GetString());
        Assert.True(session.GetProperty("user").GetProperty("isInstanceAdmin").GetBoolean());

        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, accessToken);

        var me = await adminClient.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.True(me.GetProperty("isInstanceAdmin").GetBoolean());

        var workspaces = await adminClient.GetFromJsonAsync<JsonElement>("/api/workspaces");
        Assert.Equal(1, workspaces.GetArrayLength());
        var ws = workspaces[0];
        Assert.Equal("Acme Team", ws.GetProperty("name").GetString());
        Assert.Equal("acme-team", ws.GetProperty("slug").GetString());
        Assert.True(ws.GetProperty("isDefault").GetBoolean());
        Assert.Equal("Owner", ws.GetProperty("myRole").GetString());

        var projects = await adminClient.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.Contains(projects.EnumerateArray(), p =>
            p.GetProperty("isImplicit").GetBoolean() &&
            p.GetProperty("name").GetString() == "速记本" &&
            p.GetProperty("visibility").GetString() == "Private");

        var settings = await adminClient.GetFromJsonAsync<JsonElement>("/api/admin/settings");
        Assert.True(settings.GetProperty("allowLocalRegistration").GetBoolean());
        Assert.True(settings.GetProperty("allowOidcCreateUser").GetBoolean());

        var afterConfig = await anon.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(afterConfig.GetProperty("needsSetup").GetBoolean());
    }

    [Fact]
    public async Task CompleteSetup_ConcurrentRequests_AllowsOnlySingleWinner()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(
            environment: "Production",
            extraConfig: CleanProductionConfig,
            enableBootstrapAdmin: false);

        var tasks = Enumerable.Range(1, 5).Select(async i =>
        {
            var client = factory.CreateApiClient();
            var res = await client.PostAsJsonAsync("/api/auth/setup", new
            {
                username = $"admin{i}",
                displayName = $"Admin {i}",
                email = $"admin{i}@noa.test",
                password = "ConcurrentPassword!2026",
                workspaceName = $"Workspace {i}",
                workspaceSlug = $"ws-{i}"
            });
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            return (res.StatusCode, Body: body);
        }).ToArray();

        var results = await Task.WhenAll(tasks);

        var winners = results.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        var conflicts = results.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToList();

        Assert.Single(winners);
        Assert.Equal(4, conflicts.Count);
        Assert.All(conflicts, c =>
            Assert.Equal("already_initialized", c.Body.GetProperty("code").GetString()));

        var winnerToken = winners[0].Body.GetProperty("accessToken").GetString()!;
        var adminClient = factory.CreateApiClient();
        AuthTestHelpers.SetBearer(adminClient, winnerToken);

        var users = await adminClient.GetFromJsonAsync<JsonElement>("/api/admin/users");
        var humanAdmins = users.EnumerateArray()
            .Where(u => u.GetProperty("kind").GetString() == "Human" && u.GetProperty("isInstanceAdmin").GetBoolean())
            .ToList();
        Assert.Single(humanAdmins);
    }

    [Fact]
    public async Task BootstrapAdminEnabled_SkipsOobe_AndRejectsSetup()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        await using var factory = fixture.CreateFactory(
            environment: "Production",
            extraConfig: CleanProductionConfig,
            enableBootstrapAdmin: true);

        var anon = factory.CreateApiClient();

        var config = await anon.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(config.GetProperty("needsSetup").GetBoolean());
        Assert.False(config.GetProperty("setupTokenRequired").GetBoolean());

        var setupRes = await anon.PostAsJsonAsync("/api/auth/setup", new
        {
            username = "intruder",
            displayName = "Intruder",
            email = "intruder@noa.test",
            password = "IntruderPassword!2026"
        });
        Assert.Equal(HttpStatusCode.Conflict, setupRes.StatusCode);
        var body = await setupRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("already_initialized", body.GetProperty("code").GetString());
    }
}
