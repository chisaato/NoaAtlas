using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Domain;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

public sealed record WorkspaceResolutionResult(
    Workspace? Workspace,
    WorkspaceRole? Role,
    bool ExplicitRequested,
    bool InvalidIdentifier,
    bool NotFound,
    bool Forbidden);

public static class WorkspaceResolutionResultExtensions
{
    /// <summary>
    /// 统一将工作区解析失败状态映射为标准 HTTP 错误响应，避免各 Controller 重复分支。
    /// </summary>
    public static ActionResult? ToErrorActionResult(
        this WorkspaceResolutionResult wsResult,
        ControllerBase controller,
        bool notFoundAsBadRequest = false)
    {
        if (wsResult.InvalidIdentifier)
        {
            return controller.BadRequest(new ApiErrorResponse("invalid_workspace_id", "工作空间标识必须为有效的 UUID。"));
        }
        if (wsResult.NotFound)
        {
            var err = new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。");
            return notFoundAsBadRequest ? controller.BadRequest(err) : controller.NotFound(err);
        }
        if (wsResult.Forbidden)
        {
            return controller.Forbid();
        }
        return null;
    }
}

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
            if (!Guid.TryParse(identifier, out var workspaceId))
            {
                return new WorkspaceResolutionResult(null, null, ExplicitRequested: true, InvalidIdentifier: true, NotFound: false, Forbidden: false);
            }

            var workspace = await FindByIdAsync(workspaceId, ct);
            if (workspace is null)
            {
                return new WorkspaceResolutionResult(null, null, ExplicitRequested: true, InvalidIdentifier: false, NotFound: true, Forbidden: false);
            }

            var role = await workspaceAccess.GetMemberRoleAsync(principalId, workspace.Id, ct);
            if (!role.HasValue)
            {
                return new WorkspaceResolutionResult(null, null, ExplicitRequested: true, InvalidIdentifier: false, NotFound: false, Forbidden: true);
            }

            return new WorkspaceResolutionResult(workspace, role, ExplicitRequested: true, InvalidIdentifier: false, NotFound: false, Forbidden: false);
        }

        // 未显式传递时自动回退：优先当前用户自己的默认 Workspace（WorkspaceMember.IsDefault == true），否则最早加入的 Workspace
        var principalIds = await workspaceAccess.ExpandPrincipalGroupIdsAsync(principalId, ct);
        var memberships = await db.WorkspaceMembers
            .AsNoTracking()
            .Include(m => m.Workspace)
            .Where(m => principalIds.Contains(m.PrincipalId) && m.Workspace != null)
            .ToListAsync(ct);

        if (memberships.Count == 0)
        {
            return new WorkspaceResolutionResult(null, null, ExplicitRequested: false, InvalidIdentifier: false, NotFound: false, Forbidden: false);
        }

        var grouped = memberships
            .GroupBy(m => m.WorkspaceId)
            .Select(g => new
            {
                Workspace = g.First().Workspace!,
                Role = g.Max(x => x.Role),
                IsUserDefault = g.Any(x => x.PrincipalId == principalId && x.IsDefault),
                EarliestJoinedAt = g.Min(x => x.JoinedAt)
            })
            .OrderByDescending(x => x.IsUserDefault)
            .ThenBy(x => x.EarliestJoinedAt)
            .First();

        return new WorkspaceResolutionResult(
            grouped.Workspace,
            grouped.Role,
            ExplicitRequested: false,
            InvalidIdentifier: false,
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

    public async Task<Workspace?> FindByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await db.Workspaces
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id, ct);
    }
}
