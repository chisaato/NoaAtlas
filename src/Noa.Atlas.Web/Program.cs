using Microsoft.AspNetCore.HttpOverrides;
using OrchardCore.Environment.Extensions;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Web.Hosting;
using Serilog;

string? exportOpenApiPath = null;
string? tempKeyDirectory = null;
var filteredArgs = new List<string>(args.Length);
for (var i = 0; i < args.Length; i++)
{
    if (string.Equals(args[i], "--export-openapi", StringComparison.Ordinal))
    {
        if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
        {
            throw new ArgumentException("参数 --export-openapi 需要指定输出文件路径。");
        }
        exportOpenApiPath = args[++i];
        continue;
    }

    filteredArgs.Add(args[i]);
}

var builder = WebApplication.CreateBuilder(filteredArgs.ToArray());

if (exportOpenApiPath is not null)
{
    tempKeyDirectory = Path.Combine(Path.GetTempPath(), $"noa-atlas-openapi-keys-{Guid.CreateVersion7():N}");
    // 无数据库导出模式：跳过启动期迁移、种子与引导超管，并绑定临时本地端口
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["OpenApi:ExportOnly"] = "true",
        ["ConnectionStrings:Default"] = string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Default"))
            ? "Host=127.0.0.1;Port=1;Database=unused_no_db;Username=unused;Password=unused"
            : builder.Configuration.GetConnectionString("Default"),
        ["Auth:Jwt:KeyDirectory"] = tempKeyDirectory,
        ["Auth:DevMock:Enabled"] = "false",
        ["Auth:BootstrapAdmin:Enabled"] = "false"
    });
    builder.WebHost.UseUrls("http://127.0.0.1:0");
}

// 通过 Serilog 接管 ILoggerFactory，替代 ASP.NET Core 默认控制台/调试日志提供程序
builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .WriteTo.Console();

    SqlLoggingConfiguration.Configure(configuration, context.Configuration);
});

const string FrontendCorsPolicy = "NoaAtlasFrontend";
var trustForwardedHeaders = builder.Configuration.GetValue<bool?>("Hosting:TrustForwardedHeaders") ?? true;
var useHttpsRedirection = builder.Configuration.GetValue<bool>("Hosting:UseHttpsRedirection");

if (trustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders =
            ForwardedHeaders.XForwardedFor
            | ForwardedHeaders.XForwardedProto
            | ForwardedHeaders.XForwardedHost;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy =>
    {
        var origins = builder.Configuration
            .GetSection($"{AuthOptions.SectionName}:Cors:AllowedOrigins")
            .Get<string[]>()?
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .Select(o => o.Trim().TrimEnd('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];

        if (origins.Length == 0 && builder.Environment.IsDevelopment())
        {
            origins = ["http://localhost:17482", "http://127.0.0.1:17482"];
        }

        if (origins.Length > 0)
        {
            policy.WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .WithExposedHeaders("X-Atlas-Api-Version", "X-Atlas-Server-Version");
        }
    });
});

builder.Services.AddNoaHostEnvDataProtection();

builder.Services
    .AddOrchardCore()
    .AddMvc()
    .ConfigureServices(
        (tenantServices, hostServices) => tenantServices.ConfigureNoaTenantEnvDataProtection(hostServices),
        order: int.MaxValue)
    .Configure((app, routes, services) =>
    {
        routes.MapGet("/", async (HttpContext ctx) =>
        {
            var extensionManager = ctx.RequestServices.GetRequiredService<IExtensionManager>();
            var db = ctx.RequestServices.GetRequiredService<IssuesDbContext>();

            var canConnect = await db.Database.CanConnectAsync(ctx.RequestAborted);
            var modules = extensionManager.GetExtensions()
                .Select(e => new { e.Id, e.Manifest.Name, e.Manifest.Version })
                .OrderBy(e => e.Id)
                .ToArray();

            return Results.Ok(new
            {
                service = "Noa.Atlas",
                mode = "Orchard Core MVC Modular Framework (ocmvc, 无 CMS)",
                database = new
                {
                    provider = "PostgreSQL",
                    connected = canConnect
                },
                modules,
                endpoints = new[]
                {
                    "GET    /api/auth/config",
                    "POST   /api/auth/login",
                    "POST   /api/auth/register",
                    "POST   /api/auth/refresh",
                    "POST   /api/auth/logout",
                    "POST   /api/auth/logout-all",
                    "GET    /api/auth/sessions",
                    "DELETE /api/auth/sessions/{familyId}",
                    "POST   /api/auth/password",
                    "GET    /api/auth/oidc/{provider}/login",
                    "POST   /api/auth/oidc/{provider}/link/start",
                    "GET    /api/auth/oidc/{provider}/callback",
                    "POST   /api/auth/oidc/exchange",
                    "POST   /api/auth/oidc/link-existing",
                    "POST   /api/auth/oidc/create-user",
                    "GET    /api/auth/identities",
                    "DELETE /api/auth/identities/{id}",
                    "GET/PATCH /api/admin/settings",
                    "GET/POST  /api/admin/users",
                    "PATCH  /api/admin/users/{principalId}",
                    "GET/POST  /api/admin/invites",
                    "DELETE /api/admin/invites/{id}",
                    "GET    /api/me",
                    "GET    /api/principals",
                    "POST   /api/principals/agents",
                    "GET/POST /api/tokens",
                    "DELETE /api/tokens/{id}",
                    "GET    /api/workflows",
                    "GET    /api/projects",
                    "POST   /api/projects",
                    "PATCH  /api/projects/{id}",
                    "GET/PUT /api/projects/{id}/acl",
                    "DELETE /api/projects/{id}/acl/{principalId}",
                    "GET    /api/tasks?jql=...&projectId=...&cycleId=...",
                    "GET    /api/tasks/{idOrKey}",
                    "POST   /api/tasks",
                    "PATCH  /api/tasks/{idOrKey}",
                    "DELETE /api/tasks/{idOrKey}",
                    "POST   /api/tasks/{idOrKey}/activities",
                    "POST/DELETE /api/tasks/{idOrKey}/links",
                    "POST/DELETE /api/tasks/{idOrKey}/projects/{projectId}",
                    "GET/POST /api/cycles",
                    "POST   /api/cycles/{cycleId}/tasks",
                    "DELETE /api/cycles/{cycleId}/tasks/{idOrKey}",
                    "GET/POST /api/views",
                    "DELETE /api/views/{id}",
                    "GET    /api/starmap",
                    "POST   /api/jql/validate"
                }
            });
        });
    });

var app = builder.Build();

if (trustForwardedHeaders)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

if (useHttpsRedirection)
{
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseRouting();
app.UseCors(FrontendCorsPolicy);
app.UseOrchardCore();

if (exportOpenApiPath is not null)
{
    await app.StartAsync();
    try
    {
        var baseAddress = app.Urls.First();
        using var http = new HttpClient();
        var json = await http.GetStringAsync($"{baseAddress.TrimEnd('/')}/openapi/v1.json");
        var fullPath = Path.GetFullPath(exportOpenApiPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        await File.WriteAllTextAsync(fullPath, json);
        Console.WriteLine($"OpenAPI 3.0 契约已导出至: {fullPath}");
    }
    finally
    {
        await app.StopAsync();
        if (tempKeyDirectory is not null && Directory.Exists(tempKeyDirectory))
        {
            try
            {
                Directory.Delete(tempKeyDirectory, recursive: true);
            }
            catch
            {
                // 忽略临时目录清理异常
            }
        }
    }
    return;
}

app.Run();

public partial class Program;
