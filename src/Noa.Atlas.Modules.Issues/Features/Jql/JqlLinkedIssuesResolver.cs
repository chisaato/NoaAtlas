using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;

namespace Noa.Atlas.Modules.Issues.Features.Jql;

public sealed class JqlLinkedIssuesResolver(IssuesDbContext db)
{
    public async Task<HashSet<Guid>?> ResolveRelatedTaskIdsAsync(JqlFunctionPredicateExpr fn, CancellationToken ct)
    {
        if (fn.Args.Count is < 1 or > 3)
        {
            throw new JqlParseException("linkedIssues(idOrKey, [linkType], [direction]) 需要 1 至 3 个参数", fn.Line, fn.Column);
        }

        string? explicitDir = null;
        if (fn.Args.Count == 3 && !string.IsNullOrWhiteSpace(fn.Args[2]))
        {
            var dirArg = fn.Args[2].Trim().ToLowerInvariant();
            explicitDir = dirArg switch
            {
                "outward" => "outward",
                "inward" => "inward",
                "any" or "both" => "any",
                _ => throw new JqlParseException(
                    "linkedIssues() 第 3 个参数 direction 仅支持 outward、inward 或 any",
                    fn.Line, fn.Column)
            };
        }

        var targetArg = fn.Args[0].Trim().TrimStart('#');
        Guid? seedId;
        if (Guid.TryParse(targetArg, out var g))
        {
            seedId = g;
        }
        else if (long.TryParse(targetArg, out var num))
        {
            seedId = await db.Tasks.AsNoTracking().Where(t => t.Number == num).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        }
        else
        {
            var upper = targetArg.ToUpperInvariant();
            seedId = await db.Tasks.AsNoTracking().Where(t => t.ShortKey == upper).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct)
                ?? await db.TaskKeyAliases.AsNoTracking().Where(a => a.OldKey == upper).Select(a => (Guid?)a.TaskId).FirstOrDefaultAsync(ct);
        }

        if (!seedId.HasValue)
        {
            return null;
        }

        var relatedIds = new HashSet<Guid>();
        var hasTypeFilter = fn.Args.Count >= 2 && !string.IsNullOrWhiteSpace(fn.Args[1]);

        if (!hasTypeFilter)
        {
            var mode = explicitDir ?? "any";
            var ids = mode switch
            {
                "outward" => await db.TaskLinks.AsNoTracking()
                    .Where(l => l.SourceTaskId == seedId.Value)
                    .Select(l => l.TargetTaskId)
                    .Distinct()
                    .ToListAsync(ct),
                "inward" => await db.TaskLinks.AsNoTracking()
                    .Where(l => l.TargetTaskId == seedId.Value)
                    .Select(l => l.SourceTaskId)
                    .Distinct()
                    .ToListAsync(ct),
                _ => await db.TaskLinks.AsNoTracking()
                    .Where(l => l.SourceTaskId == seedId.Value || l.TargetTaskId == seedId.Value)
                    .Select(l => l.SourceTaskId == seedId.Value ? l.TargetTaskId : l.SourceTaskId)
                    .Distinct()
                    .ToListAsync(ct)
            };
            relatedIds.UnionWith(ids);
            return relatedIds;
        }

        var rawType = fn.Args[1].Trim();
        var lowerType = rawType.ToLowerInvariant();
        var snakeType = lowerType.Replace('-', '_');
        var compactType = snakeType.Replace("_", "");

        var (aliasKey, aliasDir) = compactType switch
        {
            "blockedby" or "dependson" => ("blocks", "inward"),
            "followedby" or "follows" => ("precedes", "inward"),
            "duplicatedby" => ("duplicates", "inward"),
            "blocks" => ("blocks", "outward"),
            "precedes" => ("precedes", "outward"),
            "duplicates" => ("duplicates", "outward"),
            "relatesto" => ("relates_to", "any"),
            _ => ((string?)null, (string?)null)
        };

        var allLinkTypes = await db.TaskLinkTypes
            .AsNoTracking()
            .Select(t => new { t.Id, t.Key, t.Name, t.OutwardLabel, t.InwardLabel, t.Semantics })
            .ToListAsync(ct);

        var outwardIds = new HashSet<Guid>();
        var inwardIds = new HashSet<Guid>();
        var anyIds = new HashSet<Guid>();

        static void AddMatch(
            Guid id,
            TaskLinkSemantics semantics,
            string inferredDir,
            string? dirOverride,
            HashSet<Guid> outward,
            HashSet<Guid> inward,
            HashSet<Guid> any)
        {
            if (semantics == TaskLinkSemantics.Symmetric)
            {
                any.Add(id);
                return;
            }

            var mode = dirOverride ?? inferredDir;
            switch (mode)
            {
                case "outward":
                    outward.Add(id);
                    break;
                case "inward":
                    inward.Add(id);
                    break;
                default:
                    any.Add(id);
                    break;
            }
        }

        if (aliasKey is not null)
        {
            var aliasDef = allLinkTypes.FirstOrDefault(t => string.Equals(t.Key, aliasKey, StringComparison.Ordinal));
            if (aliasDef is not null)
            {
                AddMatch(aliasDef.Id, aliasDef.Semantics, aliasDir!, explicitDir, outwardIds, inwardIds, anyIds);
            }
        }
        else
        {
            foreach (var def in allLinkTypes)
            {
                if (string.Equals(def.Key, snakeType, StringComparison.Ordinal) ||
                    string.Equals(def.Key.Replace("_", ""), compactType, StringComparison.Ordinal))
                {
                    AddMatch(def.Id, def.Semantics, "outward", explicitDir, outwardIds, inwardIds, anyIds);
                }
                else if (string.Equals(def.OutwardLabel.Trim(), rawType, StringComparison.OrdinalIgnoreCase))
                {
                    AddMatch(def.Id, def.Semantics, "outward", explicitDir, outwardIds, inwardIds, anyIds);
                }
                else if (string.Equals(def.InwardLabel.Trim(), rawType, StringComparison.OrdinalIgnoreCase))
                {
                    AddMatch(def.Id, def.Semantics, "inward", explicitDir, outwardIds, inwardIds, anyIds);
                }
                else if (string.Equals(def.Name.Trim(), rawType, StringComparison.OrdinalIgnoreCase))
                {
                    AddMatch(def.Id, def.Semantics, "any", explicitDir, outwardIds, inwardIds, anyIds);
                }
            }
        }

        if (outwardIds.Count == 0 && inwardIds.Count == 0 && anyIds.Count == 0)
        {
            return null;
        }

        if (outwardIds.Count > 0)
        {
            var ids = await db.TaskLinks.AsNoTracking()
                .Where(l => l.SourceTaskId == seedId.Value && outwardIds.Contains(l.LinkTypeDefinitionId))
                .Select(l => l.TargetTaskId)
                .Distinct()
                .ToListAsync(ct);
            relatedIds.UnionWith(ids);
        }

        if (inwardIds.Count > 0)
        {
            var ids = await db.TaskLinks.AsNoTracking()
                .Where(l => l.TargetTaskId == seedId.Value && inwardIds.Contains(l.LinkTypeDefinitionId))
                .Select(l => l.SourceTaskId)
                .Distinct()
                .ToListAsync(ct);
            relatedIds.UnionWith(ids);
        }

        if (anyIds.Count > 0)
        {
            var ids = await db.TaskLinks.AsNoTracking()
                .Where(l => (l.SourceTaskId == seedId.Value || l.TargetTaskId == seedId.Value) &&
                            anyIds.Contains(l.LinkTypeDefinitionId))
                .Select(l => l.SourceTaskId == seedId.Value ? l.TargetTaskId : l.SourceTaskId)
                .Distinct()
                .ToListAsync(ct);
            relatedIds.UnionWith(ids);
        }

        return relatedIds;
    }
}
