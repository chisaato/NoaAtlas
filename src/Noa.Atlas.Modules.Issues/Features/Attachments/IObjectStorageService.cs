namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public sealed record ObjectDownloadResult(
    Stream Content,
    string? ContentType,
    long? ContentLength,
    string? ETag) : IDisposable, IAsyncDisposable
{
    public void Dispose() => Content.Dispose();

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

public interface IObjectStorageService
{
    bool IsConfigured { get; }

    Task PutObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        long contentLength,
        CancellationToken ct = default);

    Task<ObjectDownloadResult?> GetObjectAsync(
        string objectKey,
        CancellationToken ct = default);

    Task DeleteObjectAsync(
        string objectKey,
        CancellationToken ct = default);
}
