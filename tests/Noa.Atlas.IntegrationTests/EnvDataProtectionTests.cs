using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noa.Atlas.IntegrationTests.Infrastructure;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using OrchardCore.Environment.Shell;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class EnvDataProtectionTests
{
    private const string TestPurpose = "Noa.Atlas.Tests.EnvDataProtection.v1";

    [Fact]
    public async Task EnvKey_PersistsAcrossHostAndTenantRestarts_WithoutContainerWarnings()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        var key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var warnings = new ConcurrentQueue<string>();

        string hostCiphertext;
        string tenantCiphertext;

        await using (var factory1 = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = key1
        }))
        {
            var captureFactory = factory1.WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging =>
                {
                    logging.AddProvider(new WarningCaptureLoggerProvider(warnings));
                });
            });
            await using (captureFactory)
            {
                var client = captureFactory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                    BaseAddress = new Uri("https://api.noa.test")
                });
                var res = await client.GetAsync("/api/auth/config");
                res.EnsureSuccessStatusCode();

                var hostKm = captureFactory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
                Assert.IsType<EnvDataProtectionXmlRepository>(hostKm.XmlRepository);
                Assert.False(hostKm.AutoGenerateKeys);

                var hostProtector = captureFactory.Services
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(TestPurpose);
                hostCiphertext = hostProtector.Protect("host-secret-payload");
                Assert.Equal("host-secret-payload", hostProtector.Unprotect(hostCiphertext));

                var shellHost = captureFactory.Services.GetRequiredService<IShellHost>();
                var tenantScope = await shellHost.GetScopeAsync("Default");
                await using (tenantScope)
                {
                    var tenantKm = tenantScope.ServiceProvider.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
                    Assert.IsType<EnvDataProtectionXmlRepository>(tenantKm.XmlRepository);
                    Assert.False(tenantKm.AutoGenerateKeys);

                    var tenantProtector = tenantScope.ServiceProvider
                        .GetRequiredService<IDataProtectionProvider>()
                        .CreateProtector(TestPurpose);
                    tenantCiphertext = tenantProtector.Protect("tenant-secret-payload");
                    Assert.Equal("tenant-secret-payload", tenantProtector.Unprotect(tenantCiphertext));

                    // 宿主页与租户页应维持不同的 ApplicationDiscriminator 隔离
                    Assert.Throws<CryptographicException>(() => tenantProtector.Unprotect(hostCiphertext));
                }

                // 主动触发宿主密钥管理初始化，验证无文件系统/加密器警告
                Assert.DoesNotContain(warnings, msg =>
                    msg.Contains("DataProtection-Keys", StringComparison.OrdinalIgnoreCase)
                    || msg.Contains("No XML encryptor configured", StringComparison.OrdinalIgnoreCase));
            }
        }

        await using (var factory2 = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = key1
        }))
        {
            var client = factory2.CreateApiClient();
            var res = await client.GetAsync("/api/auth/config");
            res.EnsureSuccessStatusCode();

            var hostProtector = factory2.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(TestPurpose);
            Assert.Equal("host-secret-payload", hostProtector.Unprotect(hostCiphertext));

            var shellHost = factory2.Services.GetRequiredService<IShellHost>();
            var tenantScope = await shellHost.GetScopeAsync("Default");
            await using (tenantScope)
            {
                var tenantProtector = tenantScope.ServiceProvider
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(TestPurpose);
                Assert.Equal("tenant-secret-payload", tenantProtector.Unprotect(tenantCiphertext));
            }
        }
    }

    [Fact]
    public async Task EnvKey_RotationViaPreviousKeys_DecryptsOldAndEncryptsWithNew()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();
        var key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var key2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        string oldHostCipher;
        string oldTenantCipher;

        await using (var factoryOld = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = key1
        }))
        {
            (await factoryOld.CreateApiClient().GetAsync("/api/auth/config")).EnsureSuccessStatusCode();
            oldHostCipher = factoryOld.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(TestPurpose)
                .Protect("old-host");

            var tenantScope = await factoryOld.Services.GetRequiredService<IShellHost>().GetScopeAsync("Default");
            await using (tenantScope)
            {
                oldTenantCipher = tenantScope.ServiceProvider
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(TestPurpose)
                    .Protect("old-tenant");
            }
        }

        string newHostCipher;
        string newTenantCipher;

        await using (var factoryRotate = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = key2,
            ["DataProtection:PreviousKeys:0"] = key1
        }))
        {
            (await factoryRotate.CreateApiClient().GetAsync("/api/auth/config")).EnsureSuccessStatusCode();

            var hostProtector = factoryRotate.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(TestPurpose);
            Assert.Equal("old-host", hostProtector.Unprotect(oldHostCipher));
            newHostCipher = hostProtector.Protect("new-host");

            var tenantScope = await factoryRotate.Services.GetRequiredService<IShellHost>().GetScopeAsync("Default");
            await using (tenantScope)
            {
                var tenantProtector = tenantScope.ServiceProvider
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(TestPurpose);
                Assert.Equal("old-tenant", tenantProtector.Unprotect(oldTenantCipher));
                newTenantCipher = tenantProtector.Protect("new-tenant");
            }
        }

        await using (var factoryKey2Only = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = key2
        }))
        {
            (await factoryKey2Only.CreateApiClient().GetAsync("/api/auth/config")).EnsureSuccessStatusCode();

            var hostProtector = factoryKey2Only.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(TestPurpose);
            Assert.Equal("new-host", hostProtector.Unprotect(newHostCipher));

            var tenantScope = await factoryKey2Only.Services.GetRequiredService<IShellHost>().GetScopeAsync("Default");
            await using (tenantScope)
            {
                var tenantProtector = tenantScope.ServiceProvider
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(TestPurpose);
                Assert.Equal("new-tenant", tenantProtector.Unprotect(newTenantCipher));
            }
        }

        await using (var factoryKey1Again = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = key1
        }))
        {
            (await factoryKey1Again.CreateApiClient().GetAsync("/api/auth/config")).EnsureSuccessStatusCode();

            var hostProtector = factoryKey1Again.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(TestPurpose);
            Assert.Throws<CryptographicException>(() => hostProtector.Unprotect(newHostCipher));

            var tenantScope = await factoryKey1Again.Services.GetRequiredService<IShellHost>().GetScopeAsync("Default");
            await using (tenantScope)
            {
                var tenantProtector = tenantScope.ServiceProvider
                    .GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector(TestPurpose);
                Assert.Throws<CryptographicException>(() => tenantProtector.Unprotect(newTenantCipher));
            }
        }
    }

    [Fact]
    public async Task EmptyEnvKey_FallsBackToDefaultBehavior()
    {
        await using var fixture = await AtlasTestFixture.CreateAsync();

        await using var factory = fixture.CreateFactory(extraConfig: new Dictionary<string, string?>
        {
            ["DataProtection:Key"] = ""
        });
        (await factory.CreateApiClient().GetAsync("/api/auth/config")).EnsureSuccessStatusCode();

        var hostKm = factory.Services.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        Assert.IsNotType<EnvDataProtectionXmlRepository>(hostKm.XmlRepository);
        Assert.True(hostKm.AutoGenerateKeys);
    }

    private sealed class WarningCaptureLoggerProvider(ConcurrentQueue<string> warnings) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new WarningCaptureLogger(warnings);
        public void Dispose() { }
    }

    private sealed class WarningCaptureLogger(ConcurrentQueue<string> warnings) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                warnings.Enqueue(formatter(state, exception));
            }
        }
    }
}
