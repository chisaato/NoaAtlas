namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public S3StorageOptions S3 { get; set; } = new();

    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(S3.Bucket) &&
        !string.IsNullOrWhiteSpace(S3.AccessKeyId) &&
        !string.IsNullOrWhiteSpace(S3.SecretAccessKey);
}

public sealed class S3StorageOptions
{
    public string Endpoint { get; set; } = string.Empty;
    public string Region { get; set; } = "us-east-1";
    public string Bucket { get; set; } = string.Empty;
    public string AccessKeyId { get; set; } = string.Empty;
    public string SecretAccessKey { get; set; } = string.Empty;
    public bool ForcePathStyle { get; set; } = true;
}
