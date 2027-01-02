using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Modules.Issues.Data;
using Noa.Atlas.Modules.Issues.Features.Common;
using Noa.Atlas.Modules.Issues.Features.Tasks;
using Noa.Atlas.Modules.Issues.Features.Workspaces;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed class PermissionAuthorizationFilter(
    ICurrentPrincipalAccessor principalAccessor,
    WorkspaceContextAccessor workspaceContext,
    IPermissionEvaluator permissionEvaluator,
    ProjectAccessService accessService,
    TaskIdentifierResolver taskResolver,
    IssuesDbContext db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor)
        {
            await next();
            return;
        }

        if (HasMetadata<IAllowAnonymous>(context) ||
            HasAttribute<AllowAuthenticatedSelfAttribute>(descriptor) ||
            HasAttribute<RequireInstanceAdminAttribute>(descriptor))
        {
            await next();
            return;
        }

        var wsAttr = GetAttribute<RequireWorkspacePermissionAttribute>(descriptor);
        if (wsAttr is not null)
        {
            if (!await HandleWorkspaceAsync(context, wsAttr))
            {
                return;
            }
            await next();
            return;
        }

        var projAttr = GetAttribute<RequireProjectPermissionAttribute>(descriptor);
        if (projAttr is not null)
        {
            if (!await HandleProjectAsync(context, projAttr))
            {
                return;
            }
            await next();
            return;
        }

        var taskAttr = GetAttribute<RequireTaskPermissionAttribute>(descriptor);
        if (taskAttr is not null)
        {
            if (!await HandleTaskAsync(context, taskAttr))
            {
                return;
            }
            await next();
            return;
        }

        await next();
    }

    private async Task<bool> HandleWorkspaceAsync(ActionExecutingContext context, RequireWorkspacePermissionAttribute attr)
    {
        var ct = context.HttpContext.RequestAborted;
        var current = await principalAccessor.GetCurrentAsync(ct);

        Guid? targetWsId = null;
        if (attr.Source == AuthzResourceSource.RouteWorkspaceId || attr.Source == AuthzResourceSource.RouteId)
        {
            if (!TryExtractGuidFromRoute(context, attr.RouteParam, out var parsedWsId))
            {
                context.Result = new BadRequestObjectResult(new ApiErrorResponse("invalid_workspace_id", "工作空间标识必须为有效的 UUID。"));
                return false;
            }

            var exists = await db.Workspaces.AsNoTracking().AnyAsync(w => w.Id == parsedWsId, ct);
            if (!exists)
            {
                context.Result = new NotFoundObjectResult(new ApiErrorResponse("workspace_not_found", "未找到指定的工作空间。"));
                return false;
            }
            targetWsId = parsedWsId;
        }
        else
        {
            var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(current.PrincipalId, ct);
            if (context.Controller is ControllerBase cb && wsResult.ToErrorActionResult(cb) is { } err)
            {
                context.Result = err;
                return false;
            }
            if (wsResult.Workspace is null)
            {
                context.Result = new ForbidResult();
                return false;
            }
            targetWsId = wsResult.Workspace.Id;
        }

        var eval = await permissionEvaluator.EvaluateWorkspaceAsync(current.PrincipalId, targetWsId.Value, attr.Permission, ct);
        if (!eval.Allowed)
        {
            context.Result = new ForbidResult();
            return false;
        }

        context.HttpContext.Items[AuthorizedRequestContextExtensions.HttpContextItemKey] =
            new AuthorizedRequestContext(current, eval, WorkspaceId: targetWsId, WorkspaceRole: eval.EffectiveWorkspaceRole);
        return true;
    }

    private async Task<bool> HandleProjectAsync(ActionExecutingContext context, RequireProjectPermissionAttribute attr)
    {
        var ct = context.HttpContext.RequestAborted;
        var current = await principalAccessor.GetCurrentAsync(ct);

        var (found, projectId) = ExtractProjectId(context, attr);
        if (!found || !projectId.HasValue)
        {
            if (attr.AllowNull)
            {
                return true;
            }
            context.Result = new BadRequestObjectResult(new ApiErrorResponse("invalid_project_id", "缺少或无效的项目标识。"));
            return false;
        }

        var projectMeta = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId.Value)
            .Select(p => new { p.Id, p.WorkspaceId })
            .FirstOrDefaultAsync(ct);

        if (projectMeta is null)
        {
            context.Result = new NotFoundObjectResult(new ApiErrorResponse("project_not_found", "未找到指定的项目。"));
            return false;
        }

        var eval = await permissionEvaluator.EvaluateProjectAsync(current.PrincipalId, projectMeta.Id, attr.Permission, taskActor: null, ct);
        if (!eval.Allowed)
        {
            context.Result = new ForbidResult();
            return false;
        }

        context.HttpContext.Items[AuthorizedRequestContextExtensions.HttpContextItemKey] =
            new AuthorizedRequestContext(
                current,
                eval,
                WorkspaceId: projectMeta.WorkspaceId,
                WorkspaceRole: eval.EffectiveWorkspaceRole,
                ProjectId: projectMeta.Id);
        return true;
    }

    private async Task<bool> HandleTaskAsync(ActionExecutingContext context, RequireTaskPermissionAttribute attr)
    {
        var ct = context.HttpContext.RequestAborted;
        var current = await principalAccessor.GetCurrentAsync(ct);

        if (!context.RouteData.Values.TryGetValue(attr.RouteParam, out var rawVal) || rawVal is null)
        {
            context.Result = new BadRequestObjectResult(new ApiErrorResponse("invalid_task_id", "缺少任务标识。"));
            return false;
        }

        var idOrKey = rawVal.ToString()?.Trim() ?? string.Empty;
        var preferredWsId = await TryGetPreferredWorkspaceIdAsync(current.PrincipalId, ct);
        var resolved = await taskResolver.ResolveForPrincipalAsync(idOrKey, preferredWsId, current.PrincipalId, accessService, ct);

        if (resolved.IsAmbiguous)
        {
            context.Result = new ConflictObjectResult(new ApiErrorResponse("ambiguous_short_key", $"短编号 \"{idOrKey}\" 在多个工作空间中存在同名任务，请指定工作空间或使用完整 ID。"));
            return false;
        }
        if (resolved.Task is null)
        {
            context.Result = new NotFoundObjectResult(new ApiErrorResponse("task_not_found", "未找到指定的任务。"));
            return false;
        }

        var eval = await permissionEvaluator.EvaluateTaskAsync(current.PrincipalId, resolved.Task, attr.Permission, ct);
        if (!eval.Allowed)
        {
            context.Result = new ForbidResult();
            return false;
        }

        context.HttpContext.Items[AuthorizedRequestContextExtensions.HttpContextItemKey] =
            new AuthorizedRequestContext(
                current,
                eval,
                WorkspaceId: resolved.Task.WorkspaceId,
                WorkspaceRole: eval.EffectiveWorkspaceRole,
                ProjectId: resolved.Task.ProjectId,
                Task: resolved.Task);
        return true;
    }

    private async Task<Guid?> TryGetPreferredWorkspaceIdAsync(Guid principalId, CancellationToken ct)
    {
        var requested = workspaceContext.GetRequestedWorkspaceIdentifier();
        if (!string.IsNullOrWhiteSpace(requested) && Guid.TryParse(requested, out var parsed))
        {
            return parsed;
        }

        var wsResult = await workspaceContext.ResolveCurrentWorkspaceResultAsync(principalId, ct);
        return wsResult.Workspace?.Id;
    }

    private static (bool Found, Guid? ProjectId) ExtractProjectId(ActionExecutingContext context, RequireProjectPermissionAttribute attr)
    {
        switch (attr.Source)
        {
            case AuthzResourceSource.RouteId:
            case AuthzResourceSource.RouteProjectId:
                return TryExtractGuidFromRoute(context, attr.ParamName, out var routeId)
                    ? (true, routeId)
                    : (false, null);

            case AuthzResourceSource.QueryProjectId:
                if (context.HttpContext.Request.Query.TryGetValue(attr.ParamName, out var qVal) &&
                    Guid.TryParse(qVal.FirstOrDefault(), out var queryId))
                {
                    return (true, queryId);
                }
                return (false, null);

            case AuthzResourceSource.BodyProjectId:
                var propName = string.IsNullOrWhiteSpace(attr.ParamName) || attr.ParamName == "id"
                    ? "ProjectId"
                    : attr.ParamName;
                foreach (var arg in context.ActionArguments.Values)
                {
                    if (arg is null) continue;
                    if (arg is Guid directGuid) return (true, directGuid);
                    var prop = arg.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
                    if (prop is null) continue;
                    var value = prop.GetValue(arg);
                    if (value is Guid g) return (true, g);
                    if (value is null) return (false, null);
                }
                return (false, null);

            default:
                return (false, null);
        }
    }

    private static bool TryExtractGuidFromRoute(ActionExecutingContext context, string paramName, out Guid id)
    {
        id = Guid.Empty;
        if (context.RouteData.Values.TryGetValue(paramName, out var val) && val is not null)
        {
            if (val is Guid g)
            {
                id = g;
                return true;
            }
            return Guid.TryParse(val.ToString(), out id);
        }
        return false;
    }

    private static bool HasMetadata<T>(ActionExecutingContext context) where T : class =>
        context.ActionDescriptor.EndpointMetadata.OfType<T>().Any();

    private static bool HasAttribute<T>(ControllerActionDescriptor descriptor) where T : Attribute =>
        descriptor.MethodInfo.GetCustomAttributes<T>(inherit: true).Any()
        || descriptor.ControllerTypeInfo.GetCustomAttributes<T>(inherit: true).Any();

    private static T? GetAttribute<T>(ControllerActionDescriptor descriptor) where T : Attribute =>
        descriptor.MethodInfo.GetCustomAttributes<T>(inherit: true).FirstOrDefault()
        ?? descriptor.ControllerTypeInfo.GetCustomAttributes<T>(inherit: true).FirstOrDefault();
}
