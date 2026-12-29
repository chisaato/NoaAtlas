using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

// 轻量任务引用联想服务：仅检索编号、短 ID、历史别名与标题，不扫描正文/评论，不做 COUNT(*)
public sealed class TaskSuggestService(
    IssuesDbContext db,
    ProjectAccessService accessService)
{
    public async Task<IReadOnlyList<TaskSuggestItemResponse>> SuggestAsync(
        Guid actorPrincipalId,
        Guid workspaceId,
        string? rawQuery,
        Guid? projectId,
        int limit,
        CancellationToken ct = default)
    {
        var effectiveLimit = Math.Clamp(limit, 1, 20);
        var accessibleIds = await accessService.GetAccessibleProjectIdsAsync(
            actorPrincipalId, AclRole.Viewer, workspaceId, ct);

        if (accessibleIds.Count == 0)
        {
            return [];
        }

        var trimmed = (rawQuery ?? string.Empty).Trim();
        var stripped = trimmed.StartsWith('#') ? trimmed[1..].Trim() : trimmed;
        var hasExactNumber = long.TryParse(stripped, out var exactNumber) && exactNumber > 0;
        var escaped = EscapeLikePattern(stripped);
        var likePattern = $"%{escaped}%";

        var query = db.Tasks
            .AsNoTracking()
            .Where(t => accessibleIds.Contains(t.ProjectId) ||
                        t.ProjectLinks.Any(pl => accessibleIds.Contains(pl.ProjectId)));

        if (!string.IsNullOrEmpty(stripped))
        {
            query = query.Where(t =>
                (hasExactNumber && (t.Number == exactNumber || t.Number.ToString().StartsWith(stripped))) ||
                (t.ShortKey != null && EF.Functions.ILike(t.ShortKey, likePattern, "\\")) ||
                EF.Functions.ILike(t.Title, likePattern, "\\") ||
                t.KeyAliases.Any(a => EF.Functions.ILike(a.OldKey, likePattern, "\\")));
        }

        var candidateTake = Math.Min(effectiveLimit * 4, 80);
        var candidates = await query
            .OrderByDescending(t => projectId.HasValue && t.ProjectId == projectId.Value)
            .ThenByDescending(t => t.State!.Category != StateCategory.Closed)
            .ThenByDescending(t => t.UpdatedAt)
            .Take(candidateTake)
            .Select(t => new SuggestCandidate(
                t.Id,
                t.Number,
                t.ShortKey,
                t.Title,
                t.ProjectId,
                t.Project!.KeyPrefix,
                t.Project.Name,
                t.State!.Category,
                t.State.Name,
                t.State.Color,
                t.UpdatedAt,
                t.KeyAliases.Select(a => a.OldKey).ToList()))
            .ToListAsync(ct);

        var ranked = candidates
            .OrderByDescending(c => ComputeMatchRank(c, stripped, hasExactNumber, exactNumber))
            .ThenByDescending(c => projectId.HasValue && c.ProjectId == projectId.Value)
            .ThenByDescending(c => c.StateCategory != StateCategory.Closed)
            .ThenByDescending(c => c.UpdatedAt)
            .Take(effectiveLimit)
            .Select(c => new TaskSuggestItemResponse(
                c.Id,
                c.Number,
                c.ShortKey,
                !string.IsNullOrWhiteSpace(c.ShortKey) ? c.ShortKey : $"#{c.Number}",
                c.Title,
                c.ProjectId,
                c.ProjectPrefix,
                c.ProjectName,
                c.StateCategory,
                c.StateName,
                c.StateColor))
            .ToList();

        return ranked;
    }

    private static int ComputeMatchRank(
        SuggestCandidate candidate,
        string term,
        bool hasExactNumber,
        long exactNumber)
    {
        if (string.IsNullOrEmpty(term))
        {
            return 0;
        }

        if ((hasExactNumber && candidate.Number == exactNumber) ||
            (!string.IsNullOrWhiteSpace(candidate.ShortKey) &&
             string.Equals(candidate.ShortKey, term, StringComparison.OrdinalIgnoreCase)) ||
            candidate.Aliases.Any(a => string.Equals(a, term, StringComparison.OrdinalIgnoreCase)))
        {
            return 3;
        }

        if (hasExactNumber && candidate.Number.ToString().StartsWith(term, StringComparison.Ordinal))
        {
            return 2;
        }

        if (!string.IsNullOrWhiteSpace(candidate.ShortKey) &&
            candidate.ShortKey.StartsWith(term, StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (candidate.Aliases.Any(a => a.StartsWith(term, StringComparison.OrdinalIgnoreCase)))
        {
            return 2;
        }

        return 1;
    }

    private static string EscapeLikePattern(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record SuggestCandidate(
        Guid Id,
        long Number,
        string? ShortKey,
        string Title,
        Guid ProjectId,
        string? ProjectPrefix,
        string ProjectName,
        StateCategory StateCategory,
        string StateName,
        string StateColor,
        DateTimeOffset UpdatedAt,
        List<string> Aliases);
}
