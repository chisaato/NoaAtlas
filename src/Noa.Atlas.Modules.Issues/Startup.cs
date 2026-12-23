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
using OrchardCore.Modules;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Jql;
using Noa.Atlas.Modules.Issues.Features.Projects;
using Noa.Atlas.Modules.Issues.Features.StarMap;
using Noa.Atlas.Modules.Issues.Features.Tasks;
using Noa.Atlas.Modules.Issues.Features.Workflows;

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

        services.AddScoped<ProjectAccessService>();
        services.AddScoped<WorkflowService>();
        services.AddScoped<ProjectsService>();
        services.AddScoped<TaskIdentifierResolver>();
        services.AddScoped<TaskService>();
        services.AddScoped<StarMapService>();
        services.AddScoped<JqlCompiler>();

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
                }
            }
        }
    }

    public override void Configure(IApplicationBuilder builder, IEndpointRouteBuilder routes, IServiceProvider serviceProvider)
    {
        builder.UseAuthentication();
        builder.UseAuthorization();

        // 模块租户启动时执行 EF Core Migrations、确保基础种子数据以及幂等超管/动态策略初始化
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IssuesDbContext>();
        IssuesDbInitializer.EnsureInitialized(db);

        var bootstrap = scope.ServiceProvider.GetRequiredService<BootstrapAdminSeeder>();
        bootstrap.SeedAsync().GetAwaiter().GetResult();
    }
}
