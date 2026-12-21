using OrchardCore.Environment.Extensions;
using Noa.Atlas.Modules.Issues.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOrchardCore()
    .AddMvc()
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
                    "POST   /api/jql/validate",
                    "POST   /api/mcp"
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
