using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public sealed class LocalObjectStorageService(
    IOptions<StorageOptions> options,
    IHostEnvironment environment) : IObjectStorageService
{
    private readonly StorageOptions _options = options.Value;
    private readonly IHostEnvironment _environment = environment;

    public bool IsConfigured => _options.Local.IsConfigured;

    public async Task PutObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        long contentLength,
        CancellationToken ct = default)
    {
        var fullPath = ResolveSafeFullPath(objectKey);
        var parentDir = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("无法确定目标附件的父目录。");

        Directory.CreateDirectory(parentDir);

        // 先写入同目录唯一临时文件再原子重命名，避免并发读写半成品文件
        var tempPath = Path.Combine(parentDir, $".{Guid.NewGuid():N}.tmp");
        var moved = false;
        try
        {
            await using (var fs = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await content.CopyToAsync(fs, ct);
                await fs.FlushAsync(ct);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            moved = true;
        }
        finally
        {
            if (!moved && File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // best-effort 清理失败的临时文件
                }
            }
        }
    }

    public Task<ObjectDownloadResult?> GetObjectAsync(
        string objectKey,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var fullPath = ResolveSafeFullPath(objectKey);
        if (!File.Exists(fullPath))
        {
            return Task.FromResult<ObjectDownloadResult?>(null);
        }

        try
        {
            var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);

            return Task.FromResult<ObjectDownloadResult?>(new ObjectDownloadResult(
                stream,
                ContentType: null,
                ContentLength: stream.Length,
                ETag: null));
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult<ObjectDownloadResult?>(null);
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult<ObjectDownloadResult?>(null);
        }
    }

    public Task DeleteObjectAsync(
        string objectKey,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var fullPath = ResolveSafeFullPath(objectKey);
        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch (FileNotFoundException)
        {
            // 文件已不存在，保持删除幂等
        }
        catch (DirectoryNotFoundException)
        {
            // 父目录不存在，保持删除幂等
        }

        return Task.CompletedTask;
    }

    private string ResolveSafeFullPath(string objectKey)
    {
        if (string.IsNullOrWhiteSpace(objectKey))
        {
            throw new ArgumentException("objectKey 不能为空。", nameof(objectKey));
        }

        if (objectKey.Contains('\0'))
        {
            throw new ArgumentException("objectKey 不能包含 NUL 字符。", nameof(objectKey));
        }

        if (objectKey.Contains('\\'))
        {
            throw new ArgumentException("objectKey 不能包含反斜杠。", nameof(objectKey));
        }

        if (objectKey.StartsWith('/') || Path.IsPathRooted(objectKey))
        {
            throw new ArgumentException("objectKey 不能为绝对路径。", nameof(objectKey));
        }

        var segments = objectKey.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                throw new ArgumentException($"objectKey 包含非法路径段: '{objectKey}'。", nameof(objectKey));
            }
        }

        var rootDir = GetRootDirectoryOrThrow();
        var combined = Path.Combine([rootDir, .. segments]);
        var fullPath = Path.GetFullPath(combined);

        var rootWithSeparator = rootDir.EndsWith(Path.DirectorySeparatorChar)
            ? rootDir
            : rootDir + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (!fullPath.StartsWith(rootWithSeparator, comparison))
        {
            throw new ArgumentException($"objectKey 越界访问存储根目录: '{objectKey}'。", nameof(objectKey));
        }

        return fullPath;
    }

    private string GetRootDirectoryOrThrow()
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("本地对象存储未配置。");
        }

        var configuredRoot = _options.Local.RootPath.Trim();
        return Path.IsPathFullyQualified(configuredRoot)
            ? Path.GetFullPath(configuredRoot)
            : Path.GetFullPath(Path.Combine(_environment.ContentRootPath, configuredRoot));
    }
}
