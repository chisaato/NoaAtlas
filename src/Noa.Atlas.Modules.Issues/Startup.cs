using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OrchardCore.Modules;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.Attachments;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Jql;
using Noa.Atlas.Modules.Issues.Features.Labels;
using Noa.Atlas.Modules.Issues.Features.Meta;
using Noa.Atlas.Modules.Issues.Features.Projects;
using Noa.Atlas.Modules.Issues.Features.StarMap;
using Noa.Atlas.Modules.Issues.Features.Tasks;
using Noa.Atlas.Modules.Issues.Features.Workflows;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues;

public sealed class Startup : StartupBase
{
    public override void ConfigureServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);

        services.AddOptions<AuthOptions>()
            .BindConfiguration(AuthOptions.SectionName);

        services.AddOptions<StorageOptions>()
            .BindConfiguration(StorageOptions.SectionName);

        services.AddSingleton<IObjectStorageService>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<StorageOptions>>();
            return options.Value.ResolveProvider() switch
            {
                StorageProviderKind.Local => new LocalObjectStorageService(
                    options,
                    sp.GetRequiredService<IHostEnvironment>()),
                StorageProviderKind.S3 => new S3ObjectStorageService(options),
                _ => new DisabledObjectStorageService()
            };
        });

        services.AddHttpClient(OidcClientService.HttpClientName);

        services.AddDbContext<IssuesDbContext>((sp, options) =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var connStr = config.GetConnectionString("Default")
                ?? throw new InvalidOperationException("缺少 ConnectionStrings:Default 配置。");

            options.UseNpgsql(connStr, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__ef_migrations_history", "issues");
            });
            options.AddInterceptors(sp.GetRequiredService<CoAuthorAuditInterceptor>());
        });

        services.AddSingleton<JwtSigningKeyProvider>();
        services.AddSingleton<PasswordService>();
        services.AddSingleton<JwtTokenService>();
        services.AddScoped<ICurrentPrincipalAccessor, HttpCurrentPrincipalAccessor>();
        services.AddScoped<UserProvisioningService>();
        services.AddScoped<RefreshTokenService>();
        services.AddScoped<InstanceSettingsService>();
        services.AddScoped<BootstrapAdminSeeder>();
        services.AddScoped<OidcClientService>();
        services.AddScoped<OidcAuthFlowService>();

        services.AddScoped<WorkspaceAccessService>();
        services.AddScoped<WorkspaceContextAccessor>();
        services.AddScoped<WorkspaceAdminGuard>();
        services.AddSingleton<AuthzTelemetry>();
        services.AddScoped<AuthzAuditWriter>();
        services.AddScoped<IPermissionEvaluator, PermissionEvaluator>();
        services.AddScoped<PermissionSchemeService>();
        services.AddScoped<WorkspaceGroupService>();
        services.AddScoped<PermissionAuthorizationFilter>();
        services.AddScoped<ProjectAccessService>();
        services.AddScoped<WorkflowService>();
        services.AddScoped<WorkflowTemplateService>();
        services.AddScoped<ProjectsService>();
        services.AddScoped<ProjectTemplateMigrationService>();
        services.AddScoped<TaskIdentifierResolver>();
        services.AddScoped<TaskService>();
        services.AddScoped<TaskQueryService>();
        services.AddScoped<TaskSuggestService>();
        services.AddScoped<LabelSetService>();
        services.AddScoped<TaskLabelsService>();
        services.AddScoped<TaskLinkTypesService>();
        services.AddScoped<TaskLinkService>();
        services.AddScoped<StarMapConstellationService>();
        services.AddSingleton<StarMapSnapshotQueue>();
        services.AddScoped<StarMapSnapshotService>();
        services.AddSingleton<StarMapSnapshotWorker>();
        services.AddScoped<IModularTenantEvents, StarMapSnapshotTenantEvents>();
        services.AddScoped<JqlLinkedIssuesResolver>();
        services.AddScoped<JqlCompiler>();
        services.AddScoped<IdempotencyService>();
        services.AddScoped<CoAuthorContextAccessor>();
        services.AddScoped<CoAuthorAuditInterceptor>();

        services.AddAuthentication(NoaAuthDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, NoaAuthenticationHandler>(
                NoaAuthDefaults.AuthenticationScheme,
                _ => { });

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AuthPolicies.InstanceAdmin, policy =>
                policy.RequireAuthenticatedUser().RequireClaim("is_admin", "true"));
        });

        services.AddControllers(options =>
        {
            options.Conventions.Add(new ApiSecurityConvention());
        })
            .AddJsonOptions(o =>
            {
                o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        services.AddOpenApi("v1", options =>
        {
            // 显式锁定 OpenAPI 3.0，确保 Go oapi-codegen 等代码生成器兼容
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
            options.AddDocumentTransformer((document, context, ct) =>
            {
                document.Info.Title = "NoaAtlas API";
                document.Info.Version = "v1";
                // 清空动态绑定端口生成的 servers，并对 tags 稳定排序，保证离线导出与防漂移比对完全确定
                document.Servers?.Clear();
                if (document.Tags is { Count: > 1 })
                {
                    var sortedTags = document.Tags
                        .OrderBy(t => t.Name, StringComparer.Ordinal)
                        .ToList();
                    document.Tags.Clear();
                    foreach (var tag in sortedTags)
                    {
                        document.Tags.Add(tag);
                    }
                }
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, ct) =>
            {
                if (string.Equals(operation.OperationId, "downloadAttachment", StringComparison.Ordinal) &&
                    operation.Responses is not null)
                {
                    operation.Responses["200"] = new OpenApiResponse
                    {
                        Description = "OK",
                        Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/octet-stream"] = new()
                            {
                                Schema = new OpenApiSchema
                                {
                                    Type = JsonSchemaType.String,
                                    Format = "binary"
                                }
                            }
                        }
                    };
                }
                return Task.CompletedTask;
            });
            options.AddSchemaTransformer((schema, context, ct) =>
            {
                var rawType = context.JsonTypeInfo.Type;
                var type = Nullable.GetUnderlyingType(rawType) ?? rawType;
                if (type.IsEnum)
                {
                    schema.Type = JsonSchemaType.String;
                    schema.Format = null;
                    schema.Enum = Enum.GetNames(type)
                        .Select(name => (JsonNode)JsonValue.Create(name)!)
                        .ToList();
                }
                else if (type == typeof(int) || type == typeof(long) || type == typeof(short) ||
                         type == typeof(byte) || type == typeof(uint) || type == typeof(ulong) ||
                         type == typeof(ushort) || type == typeof(sbyte))
                {
                    // 收敛 .NET 10 默认 AllowReadingFromString 产生的 anyOf[integer,string]，避免 Go 生成 union struct
                    schema.Type = JsonSchemaType.Integer;
                    schema.Pattern = null;
                    schema.AnyOf?.Clear();
                }
                else if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
                {
                    schema.Type = JsonSchemaType.Number;
                    schema.Pattern = null;
                    schema.AnyOf?.Clear();
                }
                return Task.CompletedTask;
            });
        });
    }

    private sealed class ApiSecurityConvention : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            var authorizePolicy = new AuthorizationPolicyBuilder()
                .AddAuthenticationSchemes(NoaAuthDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build();

            foreach (var controller in application.Controllers)
            {
                if (controller.Attributes.OfType<ApiControllerAttribute>().Any())
                {
                    controller.Filters.Add(new IgnoreAntiforgeryTokenAttribute());
                    controller.Filters.Add(new AuthorizeFilter(authorizePolicy));
                    controller.Filters.Add(new ServiceFilterAttribute<PermissionAuthorizationFilter>());
                }
            }
        }
    }

    public override void Configure(IApplicationBuilder builder, IEndpointRouteBuilder routes, IServiceProvider serviceProvider)
    {
        var configuration = serviceProvider.GetRequiredService<IConfiguration>();
        var (serverVersion, _) = ServerMeta.ResolveBuildInfo(configuration);

        builder.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers[ServerMeta.ApiVersionHeader] = ServerMeta.CurrentApiVersion.ToString();
                    context.Response.Headers[ServerMeta.ServerVersionHeader] = serverVersion;
                    return Task.CompletedTask;
                });
            }

            await next();
        });

        builder.UseAuthentication();
        builder.UseAuthorization();

        routes.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();

        if (configuration.GetValue<bool>("OpenApi:ExportOnly"))
        {
            return;
        }

        var environment = serviceProvider.GetRequiredService<IHostEnvironment>();
        var devMockEnabled = configuration.GetValue<bool>("Auth:DevMock:Enabled");
        if (!environment.IsDevelopment() && devMockEnabled)
        {
            var logger = serviceProvider.GetRequiredService<ILogger<Startup>>();
            logger.LogWarning(
                "检测到 Auth:DevMock:Enabled=true，但当前环境为 {EnvironmentName}（非 Development），已强制关闭 DevMock。",
                environment.EnvironmentName);
        }

        // 模块租户启动时执行 EF Core Migrations、确保基础种子数据以及幂等超管/动态策略初始化
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IssuesDbContext>();
        var seedDemoData = configuration.GetValue<bool?>("Database:SeedDemoData") ?? environment.IsDevelopment();
        IssuesDbInitializer.EnsureInitialized(
            db,
            seedDevAgentToken: environment.IsDevelopment() && devMockEnabled,
            seedDemoData: seedDemoData);

        var bootstrap = scope.ServiceProvider.GetRequiredService<BootstrapAdminSeeder>();
        bootstrap.SeedAsync().GetAwaiter().GetResult();
    }
}
