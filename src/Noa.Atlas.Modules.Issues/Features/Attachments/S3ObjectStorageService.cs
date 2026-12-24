using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;

namespace Noa.Atlas.Modules.Issues.Features.Attachments;

public sealed class S3ObjectStorageService(IOptions<StorageOptions> options) : IObjectStorageService, IDisposable
{
    private readonly StorageOptions _options = options.Value;
    private readonly object _clientLock = new();
    private AmazonS3Client? _client;
    private bool _disposed;

    public bool IsConfigured => _options.S3.IsConfigured;

    public async Task PutObjectAsync(
        string objectKey,
        Stream content,
        string contentType,
        long contentLength,
        CancellationToken ct = default)
    {
        var client = GetClientOrThrow();
        var req = new PutObjectRequest
        {
            BucketName = _options.S3.Bucket,
            Key = objectKey,
            InputStream = content,
            ContentType = contentType,
            AutoCloseStream = false,
            UseChunkEncoding = false
        };
        if (contentLength >= 0)
        {
            req.Headers.ContentLength = contentLength;
        }

        await client.PutObjectAsync(req, ct);
    }

    public async Task<ObjectDownloadResult?> GetObjectAsync(
        string objectKey,
        CancellationToken ct = default)
    {
        var client = GetClientOrThrow();
        try
        {
            var resp = await client.GetObjectAsync(new GetObjectRequest
            {
                BucketName = _options.S3.Bucket,
                Key = objectKey
            }, ct);

            return new ObjectDownloadResult(
                new OwnedResponseStream(resp),
                resp.Headers.ContentType,
                resp.Headers.ContentLength >= 0 ? resp.Headers.ContentLength : null,
                resp.ETag);
        }
        catch (AmazonS3Exception ex) when (
            ex.StatusCode == System.Net.HttpStatusCode.NotFound ||
            string.Equals(ex.ErrorCode, "NoSuchKey", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ex.ErrorCode, "NotFound", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
    }

    public async Task DeleteObjectAsync(
        string objectKey,
        CancellationToken ct = default)
    {
        var client = GetClientOrThrow();
        await client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = _options.S3.Bucket,
            Key = objectKey
        }, ct);
    }

    private AmazonS3Client GetClientOrThrow()
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("对象存储未配置。");
        }

        if (_client is not null)
        {
            return _client;
        }

        lock (_clientLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is not null)
            {
                return _client;
            }

            var s3 = _options.S3;
            var config = new AmazonS3Config
            {
                ForcePathStyle = s3.ForcePathStyle,
                // 兼容 MinIO / R2 / 轻量 S3 替身，避免强制 aws-chunked 校验头
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
            };

            if (!string.IsNullOrWhiteSpace(s3.Endpoint))
            {
                config.ServiceURL = s3.Endpoint.Trim();
                if (!string.IsNullOrWhiteSpace(s3.Region))
                {
                    config.AuthenticationRegion = s3.Region.Trim();
                }
            }
            else if (!string.IsNullOrWhiteSpace(s3.Region))
            {
                config.RegionEndpoint = RegionEndpoint.GetBySystemName(s3.Region.Trim());
            }

            var credentials = new BasicAWSCredentials(s3.AccessKeyId, s3.SecretAccessKey);
            _client = new AmazonS3Client(credentials, config);
            return _client;
        }
    }

    public void Dispose()
    {
        lock (_clientLock)
        {
            if (_disposed) return;
            _disposed = true;
            _client?.Dispose();
            _client = null;
        }
    }

    private sealed class OwnedResponseStream(GetObjectResponse response) : Stream
    {
        private readonly Stream _inner = response.ResponseStream;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            response.Dispose();
            await base.DisposeAsync();
        }
    }
}
