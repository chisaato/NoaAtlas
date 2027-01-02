using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;
using Noa.Atlas.Modules.Issues.Features.Workspaces;
using Xunit;

namespace Noa.Atlas.IntegrationTests;

public sealed class ControllerAuthorizationGuardrailTests
{
    private static readonly Type[] HttpMethodAttributeTypes =
    [
        typeof(HttpGetAttribute),
        typeof(HttpPostAttribute),
        typeof(HttpPutAttribute),
        typeof(HttpPatchAttribute),
        typeof(HttpDeleteAttribute),
        typeof(HttpHeadAttribute),
        typeof(HttpOptionsAttribute),
        typeof(HttpMethodAttribute)
    ];

    private static readonly Type[] AuthzMarkerAttributeTypes =
    [
        typeof(AllowAnonymousAttribute),
        typeof(AllowAuthenticatedSelfAttribute),
        typeof(RequireInstanceAdminAttribute),
        typeof(RequireWorkspacePermissionAttribute),
        typeof(RequireProjectPermissionAttribute),
        typeof(RequireTaskPermissionAttribute)
    ];

    [Fact]
    public void All_Controller_Actions_Must_Declare_Explicit_Authorization_Metadata()
    {
        var assembly = typeof(WorkspacesController).Assembly;
        var controllerTypes = assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .OrderBy(t => t.FullName)
            .ToArray();

        Assert.NotEmpty(controllerTypes);

        var violations = new List<string>();
        var actionCount = 0;

        foreach (var controller in controllerTypes)
        {
            var classHasMarker = AuthzMarkerAttributeTypes.Any(attr => controller.IsDefined(attr, inherit: true));
            var methods = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName && HttpMethodAttributeTypes.Any(attr => m.IsDefined(attr, inherit: true)))
                .OrderBy(m => m.Name)
                .ToArray();

            foreach (var method in methods)
            {
                actionCount++;
                var methodHasMarker = AuthzMarkerAttributeTypes.Any(attr => method.IsDefined(attr, inherit: true));
                if (!classHasMarker && !methodHasMarker)
                {
                    violations.Add($"{controller.FullName}.{method.Name}");
                }
            }
        }

        Assert.True(actionCount >= 50, $"预期至少扫描到 50 个控制器 Action，实际为 {actionCount}。");
        Assert.True(
            violations.Count == 0,
            "以下控制器 Action 缺少声明式授权特性（AllowAnonymous / AllowAuthenticatedSelf / RequireInstanceAdmin / RequireWorkspacePermission / RequireProjectPermission / RequireTaskPermission）：\n"
            + string.Join("\n", violations));
    }

    [Fact]
    public void All_Declarative_Permission_Attributes_Must_Reference_Valid_Catalog_Keys_And_Matching_Scopes()
    {
        var assembly = typeof(WorkspacesController).Assembly;
        var catalogByKey = PermissionCatalog.All.ToDictionary(d => d.Key, StringComparer.Ordinal);
        var errors = new List<string>();

        var controllerTypes = assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

        foreach (var controller in controllerTypes)
        {
            ValidateMember(controller, controller.FullName ?? controller.Name, catalogByKey, errors);
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName)
                {
                    continue;
                }
                ValidateMember(method, $"{controller.FullName}.{method.Name}", catalogByKey, errors);
            }
        }

        Assert.True(errors.Count == 0, "声明式权限特性配置存在错误：\n" + string.Join("\n", errors));
    }

    private static void ValidateMember(
        MemberInfo member,
        string displayName,
        Dictionary<string, PermissionDefinition> catalogByKey,
        List<string> errors)
    {
        foreach (var attr in member.GetCustomAttributes<RequireWorkspacePermissionAttribute>(inherit: true))
        {
            if (!catalogByKey.TryGetValue(attr.Permission, out var def))
            {
                errors.Add($"{displayName}: 未知工作空间权限键 '{attr.Permission}'");
            }
            else if (def.Scope != PermissionScope.Workspace)
            {
                errors.Add($"{displayName}: 权限键 '{attr.Permission}' 的作用域为 {def.Scope}，不能用于 RequireWorkspacePermission");
            }
        }

        foreach (var attr in member.GetCustomAttributes<RequireProjectPermissionAttribute>(inherit: true))
        {
            if (!catalogByKey.TryGetValue(attr.Permission, out var def))
            {
                errors.Add($"{displayName}: 未知项目权限键 '{attr.Permission}'");
            }
            else if (def.Scope != PermissionScope.Project)
            {
                errors.Add($"{displayName}: 权限键 '{attr.Permission}' 的作用域为 {def.Scope}，不能用于 RequireProjectPermission");
            }
        }

        foreach (var attr in member.GetCustomAttributes<RequireTaskPermissionAttribute>(inherit: true))
        {
            if (!catalogByKey.TryGetValue(attr.Permission, out var def))
            {
                errors.Add($"{displayName}: 未知任务权限键 '{attr.Permission}'");
            }
            else if (def.Scope != PermissionScope.Project)
            {
                errors.Add($"{displayName}: 权限键 '{attr.Permission}' 的作用域为 {def.Scope}，不能用于 RequireTaskPermission");
            }
        }
    }
}
