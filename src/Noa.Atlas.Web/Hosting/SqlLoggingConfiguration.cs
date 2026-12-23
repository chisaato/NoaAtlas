using Serilog;
using Serilog.Events;

namespace Noa.Atlas.Web.Hosting;

/// <summary>
/// 控制 EF Core SQL 命令日志的独立开关，默认静默（Warning），避免高频查询刷屏。
/// </summary>
public static class SqlLoggingConfiguration
{
    public const string Category = "Microsoft.EntityFrameworkCore.Database.Command";
    private const string SerilogOverrideKey = "Serilog:MinimumLevel:Override:" + Category;

    public static void Configure(LoggerConfiguration loggerConfiguration, IConfiguration configuration)
    {
        if (TryResolveExplicitSwitch(configuration, out var enabled))
        {
            Apply(loggerConfiguration, configuration, enabled);
            return;
        }

        if (configuration[SerilogOverrideKey] is null)
        {
            loggerConfiguration.MinimumLevel.Override(Category, LogEventLevel.Warning);
        }
    }

    private static void Apply(LoggerConfiguration loggerConfiguration, IConfiguration configuration, bool enabled)
    {
        if (!enabled)
        {
            loggerConfiguration.MinimumLevel.Override(Category, LogEventLevel.Warning);
            return;
        }

        var minLevel = configuration["Serilog:MinimumLevel:Default"] ?? configuration["Serilog:MinimumLevel"];
        var targetLevel =
            minLevel?.Equals("Debug", StringComparison.OrdinalIgnoreCase) == true
            || minLevel?.Equals("Verbose", StringComparison.OrdinalIgnoreCase) == true
                ? LogEventLevel.Debug
                : LogEventLevel.Information;

        loggerConfiguration.MinimumLevel.Override(Category, targetLevel);
    }

    private static bool TryResolveExplicitSwitch(IConfiguration configuration, out bool enabled)
    {
        var configured = configuration["Logging:EnableSql"]
            ?? configuration["Logging:EnableSqlLogging"]
            ?? configuration["Database:EnableSqlLogging"];

        var parsed = ParseBoolean(configured);
        if (parsed.HasValue)
        {
            enabled = parsed.Value;
            return true;
        }

        enabled = false;
        return false;
    }

    private static bool? ParseBoolean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (bool.TryParse(trimmed, out var boolVal))
        {
            return boolVal;
        }

        if (trimmed.Equals("1", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.Equals("0", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("no", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }
}
