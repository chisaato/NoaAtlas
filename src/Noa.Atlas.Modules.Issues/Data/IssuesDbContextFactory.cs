using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Noa.Atlas.Modules.Issues.Data;

public sealed class IssuesDbContextFactory : IDesignTimeDbContextFactory<IssuesDbContext>
{
    public IssuesDbContext CreateDbContext(string[] args)
    {
        var webDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "Noa.Atlas.Web"));
        if (!Directory.Exists(webDir))
        {
            webDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "src", "Noa.Atlas.Web"));
        }

        var config = new ConfigurationBuilder()
            .SetBasePath(Directory.Exists(webDir) ? webDir : Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connStr = config.GetConnectionString("Default")
            ?? "Host=localhost;Port=5432;Database=orchard;Username=postgres;Password=CHANGE_ME";

        var optionsBuilder = new DbContextOptionsBuilder<IssuesDbContext>();
        optionsBuilder.UseNpgsql(connStr, npgsql =>
        {
            npgsql.MigrationsHistoryTable("__ef_migrations_history", "issues");
        });

        return new IssuesDbContext(optionsBuilder.Options);
    }
}
