using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;

namespace Noa.Atlas.IntegrationTests.Infrastructure;

public sealed class AtlasTestFixture : IAsyncDisposable
{
    public IsolatedPostgresDatabase Database { get; }
    public string KeyDirectory { get; }
    public FakeTimeProvider TimeProvider { get; }
    public InProcessOidcServer OidcServer { get; }

    private AtlasTestFixture(IsolatedPostgresDatabase database)
    {
        Database = database;
        KeyDirectory = Path.Combine(Path.GetTempPath(), $"noa-atlas-keys-{Guid.CreateVersion7():N}");
        Directory.CreateDirectory(KeyDirectory);
        TimeProvider = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-24T00:00:00Z"));
        OidcServer = new InProcessOidcServer(() => TimeProvider.GetUtcNow());

        OidcServer.AddProvider("corp", "https://corp-idp.test", "noa-corp-client", "corp-secret");
        OidcServer.AddProvider("github", "https://github-oidc.test", "noa-gh-client", "gh-secret");
    }

    public static async Task<AtlasTestFixture> CreateAsync()
    {
        var db = await IsolatedPostgresDatabase.CreateAsync();
        return new AtlasTestFixture(db);
    }

    public AtlasWebApplicationFactory CreateFactory(
        string environment = "Development",
        IDictionary<string, string?>? extraConfig = null,
        bool useOidcProviders = true,
        bool enableBootstrapAdmin = true)
    {
        return new AtlasWebApplicationFactory(this, environment, extraConfig, useOidcProviders, enableBootstrapAdmin);
    }

    public async ValueTask DisposeAsync()
    {
        OidcServer.Dispose();
        await Database.DisposeAsync();
        if (Directory.Exists(KeyDirectory))
        {
            try
            {
                Directory.Delete(KeyDirectory, recursive: true);
            }
            catch
            {
                // 忽略临时目录清理异常
            }
        }
    }
}

public sealed class AtlasWebApplicationFactory(
    AtlasTestFixture fixture,
    string environment,
    IDictionary<string, string?>? extraConfig,
    bool useOidcProviders,
    bool enableBootstrapAdmin) : WebApplicationFactory<Program>
{
    public const string FrontendOrigin = "https://app.noa.test";
    public const string AdminUsername = "admin";
    public const string AdminPassword = "AdminPassword!2026";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = fixture.Database.ConnectionString,
                ["Auth:Jwt:SigningKey"] = "", // 刻意传入空串验证防重启空串陷阱
                ["Auth:Jwt:KeyDirectory"] = fixture.KeyDirectory,
                ["Auth:FrontendBaseUrl"] = FrontendOrigin,
                ["Auth:Cors:AllowedOrigins:0"] = FrontendOrigin,
                ["Auth:AllowedFrontendOrigins:0"] = FrontendOrigin,
                ["Auth:DevMock:Enabled"] = "false",
                ["Auth:BootstrapAdmin:Enabled"] = enableBootstrapAdmin ? "true" : "false",
                ["Auth:BootstrapAdmin:Username"] = AdminUsername,
                ["Auth:BootstrapAdmin:Email"] = "admin@noa.test",
                ["Auth:BootstrapAdmin:Password"] = AdminPassword,
                ["Auth:BootstrapAdmin:DisplayName"] = "Instance Admin"
            };

            if (useOidcProviders)
            {
                var corp = fixture.OidcServer.GetProvider("corp");
                settings["Auth:Oidc:Providers:0:Key"] = corp.Key;
                settings["Auth:Oidc:Providers:0:DisplayName"] = "企业 SSO";
                settings["Auth:Oidc:Providers:0:Authority"] = corp.Authority;
                settings["Auth:Oidc:Providers:0:ClientId"] = corp.ClientId;
                settings["Auth:Oidc:Providers:0:ClientSecret"] = corp.ClientSecret;
                settings["Auth:Oidc:Providers:0:GroupsClaim"] = "groups";
                settings["Auth:Oidc:Providers:0:Enabled"] = "true";

                var github = fixture.OidcServer.GetProvider("github");
                settings["Auth:Oidc:Providers:1:Key"] = github.Key;
                settings["Auth:Oidc:Providers:1:DisplayName"] = "GitHub OIDC";
                settings["Auth:Oidc:Providers:1:Authority"] = github.Authority;
                settings["Auth:Oidc:Providers:1:ClientId"] = github.ClientId;
                settings["Auth:Oidc:Providers:1:ClientSecret"] = github.ClientSecret;
                settings["Auth:Oidc:Providers:1:GroupsClaim"] = "groups";
                settings["Auth:Oidc:Providers:1:Enabled"] = "true";
            }

            if (extraConfig is not null)
            {
                foreach (var (k, v) in extraConfig)
                {
                    settings[k] = v;
                }
            }

            configBuilder.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(fixture.TimeProvider);

            services.RemoveAll<IOidcBackchannelHandler>();
            services.AddSingleton<IOidcBackchannelHandler>(new TestOidcBackchannelHandler(fixture.OidcServer));
        });
    }

    private sealed class TestOidcBackchannelHandler(InProcessOidcServer server) : IOidcBackchannelHandler
    {
        public HttpMessageHandler CreateHandler() => server.CreateHandler();
    }

    public HttpClient CreateNoRedirectClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://api.noa.test")
    });

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://api.noa.test")
    });
}
