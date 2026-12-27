using System.Text.RegularExpressions;

namespace Noa.Atlas.Modules.Issues.Features.Jql;

public sealed partial class JqlTemporalEvaluator
{
    public static DateTimeOffset ResolveDateTime(JqlValue value, JqlCompareExpr expr)
    {
        var now = DateTimeOffset.UtcNow;
        if (value is JqlFunctionValue fn)
        {
            var anchor = fn.Name.ToLowerInvariant() switch
            {
                "now" => now,
                "startofday" => new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero),
                "endofday" => new DateTimeOffset(now.Year, now.Month, now.Day, 23, 59, 59, TimeSpan.Zero),
                "startofweek" => StartOfWeek(now),
                "endofweek" => StartOfWeek(now).AddDays(7).AddSeconds(-1),
                "startofmonth" => new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero),
                _ => throw new JqlParseException($"不支持的时间函数 '{fn.Name}()'", fn.Line, fn.Column)
            };

            if (fn.Args.Count > 0)
            {
                anchor = ApplyOffset(anchor, fn.Args[0], fn.Line, fn.Column);
            }
            return anchor;
        }

        var raw = ((JqlLiteralValue)value).Raw;
        if (DateTimeOffset.TryParse(raw, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        if (OffsetRegex().IsMatch(raw))
        {
            return ApplyOffset(now, raw, expr.Line, expr.Column);
        }

        throw new JqlParseException($"无法解析时间值 '{raw}'", expr.Line, expr.Column);
    }

    private static DateTimeOffset StartOfWeek(DateTimeOffset dt)
    {
        var diff = (7 + (dt.DayOfWeek - DayOfWeek.Monday)) % 7;
        var monday = dt.AddDays(-diff);
        return new DateTimeOffset(monday.Year, monday.Month, monday.Day, 0, 0, 0, TimeSpan.Zero);
    }

    private static DateTimeOffset ApplyOffset(DateTimeOffset anchor, string offsetStr, int line, int col)
    {
        var m = OffsetRegex().Match(offsetStr.Trim());
        if (!m.Success)
        {
            throw new JqlParseException($"非法时间偏移 '{offsetStr}'，示例: -7d, +2w, -4h", line, col);
        }

        var amount = int.Parse(m.Groups[1].Value);
        var unit = m.Groups[2].Value.ToLowerInvariant();
        return unit switch
        {
            "m" => anchor.AddMinutes(amount),
            "h" => anchor.AddHours(amount),
            "d" => anchor.AddDays(amount),
            "w" => anchor.AddDays(amount * 7),
            _ => anchor
        };
    }

    [GeneratedRegex(@"^([+-]?\d+)([mhdw])$", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetRegex();
}
