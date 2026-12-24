using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

public sealed record WorkspaceResolutionResult(
    Workspace? Workspace,
    WorkspaceRole? Role,
    bool ExplicitRequested,
    bool NotFound,
    bool Forbidden);

public sealed class WorkspaceContextAccessor(
    IHttpContextAccessor httpContextAccessor,
    IssuesDbContext db,
    WorkspaceAccessService workspaceAccess)
{
    public const string WorkspaceHeaderName = "X-Workspace-Id";
    public const string WorkspaceQueryName = "workspaceId";

    public string? GetRequestedWorkspaceIdentifier()
    {
        var ctx = httpContextAccessor.HttpContext;
        if (ctx is null)
        {
            return null;
        }

        if (ctx.Request.Headers.TryGetValue(WorkspaceHeaderName, out var headerValues))
        {
            var headerVal = headerValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(headerVal))
            {
                return headerVal;
            }
        }

        if (ctx.Request.Query.TryGetValue(WorkspaceQueryName, out var queryValues))
        {
            var queryVal = queryValues.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(queryVal))
            {
                return queryVal;
            }
        }

        return null;
    }

    public async Task<WorkspaceResolutionResult> ResolveCurrentWorkspaceResultAsync(
        Guid principalId,
        CancellationToken ct = default)
    {
        var identifier = GetRequestedWorkspaceIdentifier();
        if (!string.IsNullOrWhiteSpace(identifier))
        {
            var workspace = await FindByIdOrSlugAsync(identifier, ct);
            if (workspace is null)
            {
                return new WorkspaceResolutionResult(null, null, ExplicitRequested: true, NotFound: true, Forbidden: false);
            }

            var role = await workspaceAccess.GetMemberRoleAsync(principalId, workspace.Id, ct);
            if (!role.HasValue)
            {
                return new WorkspaceResolutionResult(null, null, ExplicitRequested: true, NotFound: false, Forbidden: true);
            }

            return new WorkspaceResolutionResult(workspace, role, ExplicitRequested: true, NotFound: false, Forbidden: false);
        }

        // 未显式传递时自动回退：优先当前用户所属的默认 Workspace（IsDefault == true），否则最早加入的 Workspace
        var principalIds = await workspaceAccess.ExpandPrincipalGroupIdsAsync(principalId, ct);
        var memberships = await db.WorkspaceMembers
            .AsNoTracking()
            .Include(m => m.Workspace)
            .Where(m => principalIds.Contains(m.PrincipalId) && m.Workspace != null)
            .ToListAsync(ct);

        if (memberships.Count == 0)
        {
            return new WorkspaceResolutionResult(null, null, ExplicitRequested: false, NotFound: false, Forbidden: false);
        }

        var grouped = memberships
            .GroupBy(m => m.WorkspaceId)
            .Select(g => new
            {
                Workspace = g.First().Workspace!,
                Role = g.Max(x => x.Role),
                EarliestJoinedAt = g.Min(x => x.JoinedAt)
            })
            .OrderByDescending(x => x.Workspace.IsDefault)
            .ThenBy(x => x.EarliestJoinedAt)
            .First();

        return new WorkspaceResolutionResult(
            grouped.Workspace,
            grouped.Role,
            ExplicitRequested: false,
            NotFound: false,
            Forbidden: false);
    }

    public async Task<Workspace?> ResolveCurrentWorkspaceAsync(
        Guid principalId,
        CancellationToken ct = default)
    {
        var result = await ResolveCurrentWorkspaceResultAsync(principalId, ct);
        return result.Workspace;
    }

    public async Task<Workspace?> FindByIdOrSlugAsync(string idOrSlug, CancellationToken ct = default)
    {
        var trimmed = idOrSlug.Trim();
        if (Guid.TryParse(trimmed, out var id))
        {
            return await db.Workspaces
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == id, ct);
        }

        var normalizedSlug = trimmed.ToLowerInvariant();
        return await db.Workspaces
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Slug == normalizedSlug, ct);
    }
}
