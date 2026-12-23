using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Noa.Atlas.IntegrationTests.Infrastructure;

public sealed class InProcessS3Server : IAsyncDisposable
{
    public sealed record StoredObject(byte[] Data, string ContentType, string ETag);

    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, StoredObject> _objects;
    private readonly ConcurrentBag<string> _deletedKeys;

    public string Endpoint { get; }
    public int StoredObjectCount => _objects.Count;

    public IReadOnlyCollection<string> GetDeletedKeys() => _deletedKeys.ToArray();

    private InProcessS3Server(
        WebApplication app,
        string endpoint,
        ConcurrentDictionary<string, StoredObject> objects,
        ConcurrentBag<string> deletedKeys)
    {
        _app = app;
        Endpoint = endpoint;
        _objects = objects;
        _deletedKeys = deletedKeys;
    }

    public static async Task<InProcessS3Server> StartAsync()
    {
        var objects = new ConcurrentDictionary<string, StoredObject>(StringComparer.Ordinal);
        var deletedKeys = new ConcurrentBag<string>();

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.MapMethods("/{bucket}/{*key}", ["PUT", "GET", "HEAD", "DELETE"], async (HttpContext ctx, string bucket, string key) =>
        {
            var fullKey = $"{bucket}/{key}";
            switch (ctx.Request.Method)
            {
                case "PUT":
                {
                    using var ms = new MemoryStream();
                    await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
                    var data = ms.ToArray();
                    var contentType = ctx.Request.ContentType ?? "application/octet-stream";
                    var etag = $"\"{Convert.ToHexStringLower(MD5.HashData(data))}\"";
                    objects[fullKey] = new StoredObject(data, contentType, etag);
                    ctx.Response.Headers.ETag = etag;
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    break;
                }
                case "GET":
                case "HEAD":
                {
                    if (!objects.TryGetValue(fullKey, out var obj))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                        ctx.Response.ContentType = "application/xml";
                        await ctx.Response.WriteAsync(
                            $"<Error><Code>NoSuchKey</Code><Message>The specified key does not exist.</Message><Key>{System.Security.SecurityElement.Escape(key)}</Key></Error>",
                            ctx.RequestAborted);
                        break;
                    }

                    ctx.Response.ContentType = obj.ContentType;
                    ctx.Response.ContentLength = obj.Data.LongLength;
                    ctx.Response.Headers.ETag = obj.ETag;
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    if (ctx.Request.Method == "GET")
                    {
                        await ctx.Response.Body.WriteAsync(obj.Data, ctx.RequestAborted);
                    }
                    break;
                }
                case "DELETE":
                {
                    objects.TryRemove(fullKey, out _);
                    deletedKeys.Add(fullKey);
                    ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                    break;
                }
            }
        });

        await app.StartAsync();
        var server = app.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
        var endpoint = addresses?.FirstOrDefault()
            ?? throw new InvalidOperationException("InProcessS3Server 未绑定到监听地址。");

        return new InProcessS3Server(app, endpoint.TrimEnd('/'), objects, deletedKeys);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
