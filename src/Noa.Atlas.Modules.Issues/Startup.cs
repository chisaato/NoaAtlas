using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

        services.AddScoped<ICurrentPrincipalAccessor, HttpCurrentPrincipalAccessor>();
        services.AddScoped<ProjectAccessService>();
        services.AddScoped<WorkflowService>();
        services.AddScoped<ProjectsService>();
        services.AddScoped<TaskIdentifierResolver>();
        services.AddScoped<TaskService>();
        services.AddScoped<StarMapService>();
        services.AddScoped<JqlCompiler>();

        services.AddControllers(options =>
        {
            options.Conventions.Add(new ApiIgnoreAntiforgeryConvention());
        })
            .AddJsonOptions(o =>
            {
                o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });
    }

    private sealed class ApiIgnoreAntiforgeryConvention : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            foreach (var controller in application.Controllers)
            {
                if (controller.Attributes.OfType<ApiControllerAttribute>().Any())
                {
                    controller.Filters.Add(new IgnoreAntiforgeryTokenAttribute());
                }
            }
        }
    }

    public override void Configure(IApplicationBuilder builder, IEndpointRouteBuilder routes, IServiceProvider serviceProvider)
    {
        // 模块租户启动时执行 EF Core Migrations 并确保初始化种子数据就绪
        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IssuesDbContext>();
        IssuesDbInitializer.EnsureInitialized(db);
    }
}
