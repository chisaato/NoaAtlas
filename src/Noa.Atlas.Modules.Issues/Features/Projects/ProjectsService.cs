using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Projects;

public sealed record EffectiveNamespace(Guid NamespaceProjectId, string? KeyPrefix);

public sealed class ProjectsService(IssuesDbContext db)
{
    public const int MaxAgentInstructionsLength = 16000;

    public static (bool Ok, string? Normalized, string? Error) NormalizeAgentInstructions(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (true, null, null);
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxAgentInstructionsLength)
        {
            return (false, null, $"项目 Agent 指令长度不能超过 {MaxAgentInstructionsLength} 个字符。");
        }

        return (true, trimmed, null);
    }

    public async Task<string?> ResolveEffectiveAgentInstructionsAsync(
        Guid workspaceId,
        string projectPath,
        CancellationToken ct = default)
    {
        var nodes = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId && p.AgentInstructions != null)
            .Select(p => new ProjectInstructionNode(p.Id, p.Path.ToString(), p.AgentInstructions))
            .ToListAsync(ct);

        return ComposeEffectiveAgentInstructions(projectPath, nodes);
    }

    public async Task<Dictionary<Guid, string?>> ResolveEffectiveAgentInstructionsForWorkspaceAsync(
        Guid workspaceId,
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default)
    {
        var result = new Dictionary<Guid, string?>(projectIds.Count);
        if (projectIds.Count == 0)
        {
            return result;
        }

        var allNodes = await db.Projects
            .AsNoTracking()
            .Where(p => p.WorkspaceId == workspaceId)
            .Select(p => new ProjectInstructionNode(p.Id, p.Path.ToString(), p.AgentInstructions))
            .ToListAsync(ct);

        var nonEmptyNodes = allNodes
            .Where(n => !string.IsNullOrWhiteSpace(n.AgentInstructions))
            .ToList();
        var pathById = allNodes.ToDictionary(n => n.Id, n => n.Path);

        foreach (var id in projectIds)
        {
            result[id] = pathById.TryGetValue(id, out var path)
                ? ComposeEffectiveAgentInstructions(path, nonEmptyNodes)
                : null;
        }

        return result;
    }

    private static string? ComposeEffectiveAgentInstructions(
        string targetPath,
        IReadOnlyList<ProjectInstructionNode> candidates)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || candidates.Count == 0)
        {
            return null;
        }

        var segments = candidates
            .Where(c => !string.IsNullOrWhiteSpace(c.AgentInstructions) && IsSelfOrAncestor(c.Path, targetPath))
            .OrderBy(c => CountPathDepth(c.Path))
            .ThenBy(c => c.Path.Length)
            .Select(c => c.AgentInstructions!.Trim())
            .ToList();

        return segments.Count == 0 ? null : string.Join("\n\n", segments);
    }

    private static bool IsSelfOrAncestor(string ancestorPath, string targetPath) =>
        string.Equals(targetPath, ancestorPath, StringComparison.Ordinal) ||
        targetPath.StartsWith(ancestorPath + ".", StringComparison.Ordinal);

    private static int CountPathDepth(string path)
    {
        var depth = 1;
        foreach (var ch in path)
        {
            if (ch == '.')
            {
                depth++;
            }
        }
        return depth;
    }

    private sealed record ProjectInstructionNode(Guid Id, string Path, string? AgentInstructions);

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
