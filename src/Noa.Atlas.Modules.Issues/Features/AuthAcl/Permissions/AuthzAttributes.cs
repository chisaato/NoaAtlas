namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public enum AuthzResourceSource
{
    RouteId = 0,
    RouteProjectId = 1,
    BodyProjectId = 2,
    QueryProjectId = 3,
    WorkspaceHeaderOrDefault = 4,
    RouteWorkspaceId = 5
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireWorkspacePermissionAttribute(
    string permission,
    AuthzResourceSource source = AuthzResourceSource.WorkspaceHeaderOrDefault,
    string routeParam = "id") : Attribute
{
    public string Permission { get; } = permission;
    public AuthzResourceSource Source { get; } = source;
    public string RouteParam { get; } = routeParam;
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireProjectPermissionAttribute(
    string permission,
    AuthzResourceSource source = AuthzResourceSource.RouteId,
    string paramName = "id",
    bool allowNull = false) : Attribute
{
    public string Permission { get; } = permission;
    public AuthzResourceSource Source { get; } = source;
    public string ParamName { get; } = paramName;
    public bool AllowNull { get; } = allowNull;
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireTaskPermissionAttribute(
    string permission,
    string routeParam = "idOrKey") : Attribute
{
    public string Permission { get; } = permission;
    public string RouteParam { get; } = routeParam;
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireInstanceAdminAttribute : Microsoft.AspNetCore.Authorization.AuthorizeAttribute
{
    public RequireInstanceAdminAttribute()
    {
        Policy = AuthPolicies.InstanceAdmin;
    }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AllowAuthenticatedSelfAttribute : Attribute;
