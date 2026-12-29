using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

/// <summary>
/// 任务多词 AND 检索过滤器：按空白分词后要求每个词条至少命中标题、短 Key、描述、编号或评论内容之一。
/// </summary>
public static class TaskSearchFilter
{
    public const int MaxSearchTokens = 8;
    private const string CommentAction = "COMMENTED";

    public static IReadOnlyList<string> Tokenize(string? searchTerm)
    {
        if (string.IsNullOrWhiteSpace(searchTerm))
        {
            return [];
        }

        var rawTokens = searchTerm.Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(Math.Min(rawTokens.Length, MaxSearchTokens));

        foreach (var token in rawTokens)
        {
            if (seen.Add(token))
            {
                result.Add(token);
                if (result.Count >= MaxSearchTokens)
                {
                    break;
                }
            }
        }

        return result;
    }

    public static IQueryable<TaskItem> Apply(IQueryable<TaskItem> query, IssuesDbContext db, string? searchTerm)
    {
        var tokens = Tokenize(searchTerm);
        if (tokens.Count == 0)
        {
            return query;
        }

        foreach (var token in tokens)
        {
            var pattern = $"%{token}%";
            var numCandidate = token.TrimStart('#');

            if (long.TryParse(numCandidate, out var num) && num > 0)
            {
                query = query.Where(t =>
                    t.Number == num ||
                    EF.Functions.ILike(t.Title, pattern) ||
                    (t.ShortKey != null && EF.Functions.ILike(t.ShortKey, pattern)) ||
                    (t.DescriptionMd != null && EF.Functions.ILike(t.DescriptionMd, pattern)) ||
                    db.TaskActivities.Any(a =>
                        a.TaskId == t.Id &&
                        a.Action == CommentAction &&
                        a.DetailMd != null &&
                        EF.Functions.ILike(a.DetailMd, pattern)));
            }
            else
            {
                query = query.Where(t =>
                    EF.Functions.ILike(t.Title, pattern) ||
                    (t.ShortKey != null && EF.Functions.ILike(t.ShortKey, pattern)) ||
                    (t.DescriptionMd != null && EF.Functions.ILike(t.DescriptionMd, pattern)) ||
                    db.TaskActivities.Any(a =>
                        a.TaskId == t.Id &&
                        a.Action == CommentAction &&
                        a.DetailMd != null &&
                        EF.Functions.ILike(a.DetailMd, pattern)));
            }
        }

        return query;
    }
}
