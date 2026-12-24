namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public sealed class DisabledObjectStorageService : IObjectStorageService
{
    public bool IsConfigured => false;

    public Task PutObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        long contentLength,
        CancellationToken ct = default) =>
        throw new InvalidOperationException("对象存储未配置。");

    public Task<ObjectDownloadResult?> GetObjectAsync(
        string objectKey,
        CancellationToken ct = default) =>
        throw new InvalidOperationException("对象存储未配置。");

    public Task DeleteObjectAsync(
        string objectKey,
        CancellationToken ct = default) =>
        throw new InvalidOperationException("对象存储未配置。");
}
