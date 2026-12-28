using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

public sealed class TaskIdentifierResolver(IssuesDbContext db)
{
    public Task<TaskItem?> ResolveAsync(string idOrKey, CancellationToken ct = default) =>
        ResolveAsync(idOrKey, workspaceId: null, ct);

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
