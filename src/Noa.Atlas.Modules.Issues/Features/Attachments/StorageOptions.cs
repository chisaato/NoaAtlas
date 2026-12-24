namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public enum StorageProviderKind
{
    None,
    S3,
    Local
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    // 可选值（忽略大小写）："Local"、"S3"、"None" 或留空（留空时若 S3 配置完整则自动兼容回退为 S3）
    public string? Provider { get; set; } = string.Empty;

    public LocalStorageOptions Local { get; set; } = new();

    public S3StorageOptions S3 { get; set; } = new();

    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;

    public bool IsConfigured => ResolveProvider() switch
    {
        StorageProviderKind.Local => Local.IsConfigured,
        StorageProviderKind.S3 => S3.IsConfigured,
        _ => false
    };

    public StorageProviderKind ResolveProvider()
    {
        if (string.IsNullOrWhiteSpace(Provider))
        {
            return S3.IsConfigured ? StorageProviderKind.S3 : StorageProviderKind.None;
        }

        var trimmed = Provider.Trim();
        if (string.Equals(trimmed, "Local", StringComparison.OrdinalIgnoreCase))
        {
            return StorageProviderKind.Local;
        }

        if (string.Equals(trimmed, "S3", StringComparison.OrdinalIgnoreCase))
        {
            return StorageProviderKind.S3;
        }

        if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
        {
            return StorageProviderKind.None;
        }

        throw new InvalidOperationException(
            $"不支持的 Storage:Provider 配置值: '{Provider}'。有效值为 Local、S3、None 或留空。");
    }
}

public sealed class LocalStorageOptions
{
    public string RootPath { get; set; } = "App_Data/attachments";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(RootPath);
}

public sealed class S3StorageOptions
{
    public string Endpoint { get; set; } = string.Empty;
    public string Region { get; set; } = "us-east-1";
    public string Bucket { get; set; } = string.Empty;
    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
    public bool ForcePathStyle { get; set; } = true;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Bucket) &&
        !string.IsNullOrWhiteSpace(AccessKeyId) &&
        !string.IsNullOrWhiteSpace(SecretAccessKey);
}
