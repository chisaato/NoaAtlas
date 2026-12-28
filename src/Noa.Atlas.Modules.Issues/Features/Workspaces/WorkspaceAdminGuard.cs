using Microsoft.AspNetCore.Mvc;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl;
using Noa.Atlas.Modules.Issues.Features.Common;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

public sealed class WorkspaceAdminGuard(
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    WorkspaceAccessService workspaceAccess)
{
    public async Task<(Guid WorkspaceId, ActionResult? Error)> RequireAdminAsync(
        ControllerBase controller,
        CancellationToken ct = default)
    {
        var current = await principalAccessor.GetCurrentAsync(ct);
        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
        if (wsResult.ToErrorActionResult(controller) is { } wsError)
        {
            return (Guid.Empty, wsError);
        }

        if (wsResult.Workspace is null)
        {
            return (Guid.Empty, controller.Forbid());
        }

        if (!await workspaceAccess.HasWorkspaceAccessAsync(
                current.PrincipalId,
                wsResult.Workspace.Id,
                WorkspaceRole.Admin,
                ct))
        {
            return (Guid.Empty, controller.Forbid());
        }

        return (wsResult.Workspace.Id, null);
    }
}
