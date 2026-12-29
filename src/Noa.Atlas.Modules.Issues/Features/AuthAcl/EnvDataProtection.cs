using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl;

public sealed class DataProtectionEnvOptions
{
    public const string SectionName = "DataProtection";
    public const string DefaultApplicationName = "Noa.Atlas";

    public string? Key { get; set; }
    public string[] PreviousKeys { get; set; } = [];
    public string? ApplicationName { get; set; }

    public static DataProtectionEnvOptions Bind(IConfiguration configuration)
    {
        var options = new DataProtectionEnvOptions();
        configuration.GetSection(SectionName).Bind(options);
        return options;
    }

    public string ResolveApplicationName() =>
        string.IsNullOrWhiteSpace(ApplicationName) ? DefaultApplicationName : ApplicationName.Trim();
}

/// <summary>
/// 基于环境变量派生的只读 Data Protection 密钥环仓库，支持无状态多副本与 PreviousKeys 平滑轮换。
/// </summary>
public sealed class EnvDataProtectionXmlRepository : IXmlRepository
{
    private static ReadOnlySpan<byte> Salt => "Noa.Atlas.DataProtection.EnvKeyRing.v1"u8;
    private static ReadOnlySpan<byte> MasterKeyInfo => "noa-atlas:dataprotection:master-key:v1"u8;
    private static ReadOnlySpan<byte> KeyIdInfo => "noa-atlas:dataprotection:key-id:v1"u8;

    private static readonly DateTimeOffset ActiveCreationDate = new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ActiveExpirationDate = new(2099, 12, 31, 23, 59, 59, TimeSpan.Zero);
    private static readonly DateTimeOffset PreviousBaseCreationDate = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PreviousExpirationDate = new(2025, 1, 1, 23, 59, 59, TimeSpan.Zero);

    private readonly IReadOnlyList<XElement> _elements;

    private EnvDataProtectionXmlRepository(IReadOnlyList<XElement> elements)
    {
        _elements = elements;
    }

    public static EnvDataProtectionXmlRepository Create(DataProtectionEnvOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Key))
        {
            throw new ArgumentException("DataProtection:Key 不能为空。", nameof(options));
        }

        var elements = new List<XElement>();
        var seenIds = new HashSet<Guid>();

        var (activeId, activeElement) = BuildKeyElement(
            options.Key,
            ActiveCreationDate,
            ActiveCreationDate,
            ActiveExpirationDate);
        seenIds.Add(activeId);
        elements.Add(activeElement);

        if (options.PreviousKeys is { Length: > 0 })
        {
            for (var i = 0; i < options.PreviousKeys.Length; i++)
            {
                var rawPrev = options.PreviousKeys[i];
                if (string.IsNullOrWhiteSpace(rawPrev))
                {
                    continue;
                }

                // 历史密钥固定标记为已过期，避免被 DefaultKeyResolver 选作新密文加密密钥
                var prevDate = PreviousBaseCreationDate.AddSeconds(-i);
                var (prevId, prevElement) = BuildKeyElement(
                    rawPrev,
                    prevDate,
                    prevDate,
                    PreviousExpirationDate);
                if (!seenIds.Add(prevId))
                {
                    continue;
                }

                elements.Add(prevElement);
            }
        }

        return new EnvDataProtectionXmlRepository(elements);
    }

    public IReadOnlyCollection<XElement> GetAllElements() =>
        _elements.Select(e => new XElement(e)).ToArray();

    public void StoreElement(XElement element, string friendlyName) =>
        throw new NotSupportedException(
            "环境变量模式的 DataProtection 密钥环为只读；如需轮换密钥，请更新 DataProtection:Key 与 DataProtection:PreviousKeys。");

    private static (Guid KeyId, XElement Element) BuildKeyElement(
        string rawKey,
        DateTimeOffset creationDate,
        DateTimeOffset activationDate,
        DateTimeOffset expirationDate)
    {
        var ikm = DecodeInputKeyMaterial(rawKey);
        var masterKey = new byte[64];
        var keyIdBytes = new byte[16];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, masterKey, Salt, MasterKeyInfo);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, keyIdBytes, Salt, KeyIdInfo);
        keyIdBytes[6] = (byte)((keyIdBytes[6] & 0x0F) | 0x50);
        keyIdBytes[8] = (byte)((keyIdBytes[8] & 0x3F) | 0x80);
        var keyId = new Guid(keyIdBytes, bigEndian: true);

        var descriptor = new AuthenticatedEncryptorDescriptor(
            new AuthenticatedEncryptorConfiguration
            {
                EncryptionAlgorithm = EncryptionAlgorithm.AES_256_CBC,
                ValidationAlgorithm = ValidationAlgorithm.HMACSHA256
            },
            new Secret(masterKey));
        var descriptorInfo = descriptor.ExportToXml();

        var element = new XElement("key",
            new XAttribute("id", keyId.ToString("D")),
            new XAttribute("version", 1),
            new XElement("creationDate", creationDate.ToString("O")),
            new XElement("activationDate", activationDate.ToString("O")),
            new XElement("expirationDate", expirationDate.ToString("O")),
            new XElement("descriptor",
                new XAttribute("deserializerType", descriptorInfo.DeserializerType.AssemblyQualifiedName!),
                descriptorInfo.SerializedDescriptorElement));

        return (keyId, element);
    }

    private static byte[] DecodeInputKeyMaterial(string raw)
    {
        var trimmed = raw.Trim();
        try
        {
            var decoded = Convert.FromBase64String(trimmed);
            if (decoded.Length >= 16)
            {
                return decoded;
            }
        }
        catch (FormatException)
        {
            // 非 Base64 密钥按 UTF-8 原文派生
        }

        return Encoding.UTF8.GetBytes(trimmed);
    }
}

public static class EnvDataProtectionServiceCollectionExtensions
{
    public static IServiceCollection AddNoaHostEnvDataProtection(this IServiceCollection services)
    {
        services.AddDataProtection();

        // 插到 KeyManagementOptionsSetup 之前，使默认密钥库与自动生成逻辑直接按 ENV 配置生效
        services.Insert(0, ServiceDescriptor.Singleton<IConfigureOptions<KeyManagementOptions>>(sp =>
        {
            var dp = DataProtectionEnvOptions.Bind(sp.GetRequiredService<IConfiguration>());
            if (string.IsNullOrWhiteSpace(dp.Key))
            {
                return new ConfigureOptions<KeyManagementOptions>(_ => { });
            }

            var repository = EnvDataProtectionXmlRepository.Create(dp);
            return new ConfigureOptions<KeyManagementOptions>(options =>
            {
                options.XmlRepository = repository;
                options.AutoGenerateKeys = false;
            });
        }));

        services.AddSingleton<IConfigureOptions<DataProtectionOptions>>(sp =>
        {
            var dp = DataProtectionEnvOptions.Bind(sp.GetRequiredService<IConfiguration>());
            if (string.IsNullOrWhiteSpace(dp.Key))
            {
                return new ConfigureOptions<DataProtectionOptions>(_ => { });
            }

            var appName = dp.ResolveApplicationName();
            return new ConfigureOptions<DataProtectionOptions>(options =>
            {
                options.ApplicationDiscriminator = appName;
            });
        });

        return services;
    }

    public static IServiceCollection ConfigureNoaTenantEnvDataProtection(
        this IServiceCollection tenantServices,
        IServiceProvider hostServices)
    {
        var dp = DataProtectionEnvOptions.Bind(hostServices.GetRequiredService<IConfiguration>());
        if (string.IsNullOrWhiteSpace(dp.Key))
        {
            return tenantServices;
        }

        // 移除 OrchardCore 租户注册的 PersistKeysToFileSystem 与默认 XmlRepository，保留租户 ApplicationDiscriminator 隔离
        for (var i = tenantServices.Count - 1; i >= 0; i--)
        {
            var descriptor = tenantServices[i];
            if (descriptor.ServiceType == typeof(IXmlRepository)
                || (descriptor.ServiceType == typeof(IConfigureOptions<KeyManagementOptions>)
                    && !string.Equals(descriptor.ImplementationType?.Name, "KeyManagementOptionsSetup", StringComparison.Ordinal)))
            {
                tenantServices.RemoveAt(i);
            }
        }

        var repository = EnvDataProtectionXmlRepository.Create(dp);
        tenantServices.Insert(0, ServiceDescriptor.Singleton<IConfigureOptions<KeyManagementOptions>>(
            new ConfigureOptions<KeyManagementOptions>(options =>
            {
                options.XmlRepository = repository;
                options.AutoGenerateKeys = false;
            })));

        return tenantServices;
    }
}
