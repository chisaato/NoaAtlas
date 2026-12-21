using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

public sealed class TaskIdentifierResolver(IssuesDbContext db)
{
    public async Task<TaskItem?> ResolveAsync(string idOrKey, CancellationToken ct = default)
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
        var direct = await db.Tasks
            .Include(t => t.Project)
            .Include(t => t.State)
            .Include(t => t.AssigneePrincipal)
                .ThenInclude(p => p!.UserProfile)
            .FirstOrDefaultAsync(t => t.ShortKey == normalizedKey, ct);

        if (direct is not null)
        {
            return direct;
        }

        var aliasTaskId = await db.TaskKeyAliases
            .AsNoTracking()
            .Where(a => a.OldKey == normalizedKey)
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
