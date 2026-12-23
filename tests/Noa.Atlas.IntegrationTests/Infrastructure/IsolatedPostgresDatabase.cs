using System.Text.Json;
using Npgsql;

namespace Noa.Atlas.IntegrationTests.Infrastructure;

public sealed class IsolatedPostgresDatabase : IAsyncDisposable
{
    private readonly string _adminConnectionString;
    public string DatabaseName { get; }
    public string ConnectionString { get; }

    private IsolatedPostgresDatabase(string adminConnectionString, string databaseName, string connectionString)
    {
        _adminConnectionString = adminConnectionString;
        DatabaseName = databaseName;
        ConnectionString = connectionString;
    }

    public static async Task<IsolatedPostgresDatabase> CreateAsync()
    {
        var baseConn = ResolveBaseConnectionString();
        var builder = new NpgsqlConnectionStringBuilder(baseConn);
        var dbName = $"noa_atlas_test_{Guid.CreateVersion7():N}";

        var adminBuilder = new NpgsqlConnectionStringBuilder(builder.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };

        await using (var conn = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\"";
            await cmd.ExecuteNonQueryAsync();
        }

        builder.Database = dbName;
        builder.Pooling = false;
        return new IsolatedPostgresDatabase(adminBuilder.ConnectionString, dbName, builder.ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await using var conn = new NpgsqlConnection(_adminConnectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)";
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // 清理失败不覆盖真实测试断言错误
        }
    }

    private static string ResolveBaseConnectionString()
    {
        var envConn = Environment.GetEnvironmentVariable("NOA_TEST_PG_CONNECTION");
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            return envConn.Trim();
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var devSettings = Path.Combine(dir.FullName, "src", "Noa.Atlas.Web", "appsettings.Development.json");
            if (File.Exists(devSettings))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(devSettings));
                if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs) &&
                    cs.TryGetProperty("Default", out var def) &&
                    !string.IsNullOrWhiteSpace(def.GetString()))
                {
                    return def.GetString()!;
                }
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("未找到测试用 PostgreSQL 连接字符串（请设置 NOA_TEST_PG_CONNECTION）。");
    }
}
