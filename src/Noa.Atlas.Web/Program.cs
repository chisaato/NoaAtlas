using OrchardCore.Environment.Extensions;
using Noa.Atlas.Modules.Issues.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOrchardCore()
    .AddMvc()
    .Configure((app, routes, services) =>
    {
        // 根路径返回服务与模块状态概览，方便确认 ocmvc 与 PostgreSQL 已就绪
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
                    "GET    /api/projects",
                    "POST   /api/projects",
                    "GET    /api/issues?projectKey=ENG&status=Todo",
                    "GET    /api/issues/{id}",
                    "POST   /api/issues",
                    "PATCH  /api/issues/{id}",
                    "DELETE /api/issues/{id}"
                }
            });
        });
    });

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();
app.UseOrchardCore();

app.Run();
