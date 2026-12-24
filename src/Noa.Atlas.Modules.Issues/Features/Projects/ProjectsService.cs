using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Projects;

public sealed record EffectiveNamespace(Guid NamespaceProjectId, string? KeyPrefix);

public sealed class ProjectsService(IssuesDbContext db)
{
    public async Task<EffectiveNamespace> ResolveNamespaceAsync(Guid projectId, CancellationToken ct = default)
    {
        var projects = await db.Projects
            .AsNoTracking()
            .Select(p => new { p.Id, p.ParentId, p.KeyPrefix })
            .ToListAsync(ct);

        var map = projects.ToDictionary(p => p.Id);
        Guid? cursor = projectId;
        var visited = new HashSet<Guid>();

        while (cursor.HasValue && map.TryGetValue(cursor.Value, out var node) && visited.Add(node.Id))
        {
            if (!string.IsNullOrWhiteSpace(node.KeyPrefix))
            {
                return new EffectiveNamespace(node.Id, node.KeyPrefix);
            }

            cursor = node.ParentId;
        }

        return new EffectiveNamespace(projectId, null);
    }

    public async Task<int> NextSequenceNumberAsync(Guid namespaceProjectId, CancellationToken ct = default)
    {
        var seq = await db.Database
            .SqlQueryRaw<int>(
                "UPDATE issues.projects SET seq_counter = seq_counter + 1 WHERE id = {0} RETURNING seq_counter AS \"Value\"",
                namespaceProjectId)
            .ToListAsync(ct);

        if (seq.Count == 0)
        {
            throw new InvalidOperationException($"Namespace project '{namespaceProjectId}' not found.");
        }

        return seq[0];
    }

    public static string BuildPathString(string? parentPath, Guid projectId)
    {
        var label = Project.ToLTreeLabel(projectId);
        return string.IsNullOrWhiteSpace(parentPath) ? label : $"{parentPath}.{label}";
    }

    public async Task<Guid> ResolveDefaultWorkflowIdAsync(string key, CancellationToken ct = default)
    {
        return await db.Workflows
            .AsNoTracking()
            .Where(w => w.WorkspaceId == null && w.Key == key)
            .Select(w => w.Id)
            .FirstAsync(ct);
    }
}
