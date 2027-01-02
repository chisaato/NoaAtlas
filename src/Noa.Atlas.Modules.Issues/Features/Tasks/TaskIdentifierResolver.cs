using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

public sealed record TaskResolveResult(TaskItem? Task, bool IsAmbiguous = false);

public sealed class TaskIdentifierResolver(IssuesDbContext db)
{
    public Task<TaskItem?> ResolveAsync(string idOrKey, CancellationToken ct = default) =>
        ResolveAsync(idOrKey, workspaceId: null, ct);

    public async Task<TaskResolveResult> ResolveForPrincipalAsync(
        string idOrKey,
        Guid? preferredWorkspaceId,
        Guid actorPrincipalId,
        ProjectAccessService accessService,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idOrKey))
        {
            return new TaskResolveResult(null);
        }

        var trimmed = idOrKey.Trim();
        if (Guid.TryParse(trimmed, out _) ||
            long.TryParse(trimmed.StartsWith('#') ? trimmed[1..] : trimmed, out _))
        {
            var globalTask = await ResolveAsync(trimmed, workspaceId: null, ct);
            return new TaskResolveResult(globalTask);
        }

        if (preferredWorkspaceId.HasValue)
        {
            var preferred = await ResolveAsync(trimmed, preferredWorkspaceId.Value, ct);
            if (preferred is not null &&
                await accessService.HasTaskAccessAsync(actorPrincipalId, preferred, AclRole.Viewer, ct))
            {
                return new TaskResolveResult(preferred);
            }
        }

        var accessibleProjectIds = await accessService.GetAccessibleProjectIdsAsync(
            actorPrincipalId, AclRole.Viewer, workspaceId: null, ct);

        if (accessibleProjectIds.Count == 0)
        {
            var fallback = preferredWorkspaceId.HasValue
                ? await ResolveAsync(trimmed, preferredWorkspaceId.Value, ct)
                : null;
            return new TaskResolveResult(fallback);
        }

        var normalizedKey = trimmed.ToUpperInvariant();
        var directMatches = await db.Tasks
            .Include(t => t.Project)
            .Include(t => t.State)
            .Include(t => t.AssigneePrincipal)
                .ThenInclude(p => p!.UserProfile)
            .Where(t => t.ShortKey == normalizedKey &&
                        (accessibleProjectIds.Contains(t.ProjectId) ||
                         t.ProjectLinks.Any(pl => accessibleProjectIds.Contains(pl.ProjectId))))
            .Take(2)
            .ToListAsync(ct);

        var candidateIds = directMatches.Select(t => t.Id).ToHashSet();

        if (directMatches.Count <= 1)
        {
            var aliasTaskIds = await db.TaskKeyAliases
                .AsNoTracking()
                .Where(a => a.OldKey == normalizedKey)
                .Select(a => a.TaskId)
                .Distinct()
                .ToListAsync(ct);

            var extraAliasIds = aliasTaskIds.Where(id => !candidateIds.Contains(id)).ToList();
            if (extraAliasIds.Count > 0)
            {
                var aliasTasks = await db.Tasks
                    .Include(t => t.Project)
                    .Include(t => t.State)
                    .Include(t => t.AssigneePrincipal)
                        .ThenInclude(p => p!.UserProfile)
                    .Where(t => extraAliasIds.Contains(t.Id) &&
                                (accessibleProjectIds.Contains(t.ProjectId) ||
                                 t.ProjectLinks.Any(pl => accessibleProjectIds.Contains(pl.ProjectId))))
                    .Take(2)
                    .ToListAsync(ct);

                directMatches.AddRange(aliasTasks);
            }
        }

        if (directMatches.Count > 1)
        {
            return new TaskResolveResult(null, IsAmbiguous: true);
        }

        if (directMatches.Count == 1)
        {
            return new TaskResolveResult(directMatches[0]);
        }

        var unauthorizedInPreferred = preferredWorkspaceId.HasValue
            ? await ResolveAsync(trimmed, preferredWorkspaceId.Value, ct)
            : null;
        return new TaskResolveResult(unauthorizedInPreferred);
    }

    public async Task<TaskItem?> ResolveAsync(string idOrKey, Guid? workspaceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idOrKey))
        {
            return null;
        }

        var trimmed = idOrKey.Trim();

        if (Guid.TryParse(trimmed, out var guid))
        {
            return await db.Tasks
                .Include(t => t.Project)
                .Include(t => t.State)
                .Include(t => t.AssigneePrincipal)
                    .ThenInclude(p => p!.UserProfile)
                .FirstOrDefaultAsync(t => t.Id == guid, ct);
        }

        var numberCandidate = trimmed.StartsWith('#') ? trimmed[1..] : trimmed;
        if (long.TryParse(numberCandidate, out var number))
        {
            return await db.Tasks
                .Include(t => t.Project)
                .Include(t => t.State)
                .Include(t => t.AssigneePrincipal)
                    .ThenInclude(p => p!.UserProfile)
                .FirstOrDefaultAsync(t => t.Number == number, ct);
        }

        var normalizedKey = trimmed.ToUpperInvariant();
        var directQuery = db.Tasks
            .Include(t => t.Project)
            .Include(t => t.State)
            .Include(t => t.AssigneePrincipal)
                .ThenInclude(p => p!.UserProfile)
            .Where(t => t.ShortKey == normalizedKey);

        if (workspaceId.HasValue)
        {
            directQuery = directQuery.Where(t => t.WorkspaceId == workspaceId.Value);
        }

        var direct = await directQuery.FirstOrDefaultAsync(ct);
        if (direct is not null)
        {
            return direct;
        }

        var aliasQuery = db.TaskKeyAliases
            .AsNoTracking()
            .Where(a => a.OldKey == normalizedKey);

        if (workspaceId.HasValue)
        {
            aliasQuery = aliasQuery.Where(a => a.WorkspaceId == workspaceId.Value);
        }

        var aliasTaskId = await aliasQuery
            .Select(a => (Guid?)a.TaskId)
            .FirstOrDefaultAsync(ct);

        if (!aliasTaskId.HasValue)
        {
            return null;
        }

        return await db.Tasks
            .Include(t => t.Project)
            .Include(t => t.State)
            .Include(t => t.AssigneePrincipal)
                .ThenInclude(p => p!.UserProfile)
            .FirstOrDefaultAsync(t => t.Id == aliasTaskId.Value, ct);
    }
}
