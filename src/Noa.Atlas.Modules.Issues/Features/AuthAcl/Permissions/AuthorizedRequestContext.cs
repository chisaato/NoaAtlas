using Microsoft.AspNetCore.Http;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed record AuthorizedRequestContext(
    PrincipalContext Principal,
    PermissionEvaluationResult Decision,
    Guid? WorkspaceId = null,
    WorkspaceRole? WorkspaceRole = null,
    Guid? ProjectId = null,
    TaskItem? Task = null);

public static class AuthorizedRequestContextExtensions
{
    public const string HttpContextItemKey = "NoaAtlas.AuthorizedRequestContext";

    public static AuthorizedRequestContext? GetAuthorizedContext(this HttpContext httpContext) =>
        httpContext.Items.TryGetValue(HttpContextItemKey, out var value)
        && value is AuthorizedRequestContext ctx
            ? ctx
            : null;
}
