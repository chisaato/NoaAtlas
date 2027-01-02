using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed record PermissionDefinitionResponse(
    string Key,
    PermissionScope Scope,
    string Category,
    string CategoryLabel,
    string Label,
    string Description,
    PermissionRiskLevel RiskLevel,
    IReadOnlyList<WorkspaceRole> DefaultWorkspaceRoles,
    IReadOnlyList<AclRole> StandardProjectRoles);

public sealed record PermissionCatalogResponse(
    IReadOnlyList<PermissionDefinitionResponse> WorkspacePermissions,
    IReadOnlyList<PermissionDefinitionResponse> ProjectPermissions);

public sealed record PermissionSchemeRuleInput(
    string PermissionKey,
    PermissionSubjectType SubjectType,
    string? SubjectKey,
    Guid? SubjectPrincipalId,
    PermissionEffect Effect);

public sealed record PermissionSchemeRuleResponse(
    Guid Id,
    string PermissionKey,
    PermissionSubjectType SubjectType,
    string? SubjectKey,
    Guid? SubjectPrincipalId,
    string? SubjectDisplayName,
    PermissionEffect Effect);

public sealed record PermissionSchemeResponse(
    Guid Id,
    Guid? WorkspaceId,
    string? Key,
    string Name,
    string? Description,
    bool IsSystem,
    bool IsDefault,
    bool IsDefaultForWorkspace,
    int BoundProjectCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<PermissionSchemeRuleResponse> Rules);

public sealed record CreatePermissionSchemeRequest(
    string Name,
    string? Description = null,
    IReadOnlyList<PermissionSchemeRuleInput>? Rules = null);

public sealed record ClonePermissionSchemeRequest(
    string? Name = null,
    string? Description = null);

public sealed record UpdatePermissionSchemeRequest(
    string? Name = null,
    string? Description = null,
    IReadOnlyList<PermissionSchemeRuleInput>? Rules = null);

public sealed record WorkspaceGroupMemberResponse(
    Guid PrincipalId,
    string DisplayName,
    string? Username,
    PrincipalKind? Kind,
    string? AvatarUrl,
    string Role);

public sealed record WorkspaceGroupResponse(
    Guid Id,
    Guid WorkspaceId,
    string Name,
    string? Description,
    int MemberCount,
    DateTimeOffset CreatedAt,
    IReadOnlyList<WorkspaceGroupMemberResponse> Members);

public sealed record CreateWorkspaceGroupRequest(
    string Name,
    string? Description = null,
    IReadOnlyList<Guid>? MemberPrincipalIds = null);

public sealed record UpdateWorkspaceGroupRequest(
    string? Name = null,
    string? Description = null);

public sealed record SetProjectPermissionSchemeRequest(
    Guid? PermissionSchemeId);

public sealed record ProjectPermissionSchemeBindingResponse(
    Guid ProjectId,
    Guid? PermissionSchemeId,
    Guid? EffectivePermissionSchemeId,
    string EffectivePermissionSchemeName);

public sealed record ProjectPermissionOverrideInput(
    string PermissionKey,
    PermissionEffect Effect,
    string? Reason = null);

public sealed record ReplaceProjectUserOverridesRequest(
    IReadOnlyList<ProjectPermissionOverrideInput> Items);

public sealed record ProjectPermissionOverrideItemResponse(
    Guid Id,
    Guid ProjectId,
    Guid PrincipalId,
    string PrincipalDisplayName,
    string PermissionKey,
    PermissionEffect Effect,
    string? Reason,
    Guid? UpdatedByPrincipalId,
    DateTimeOffset UpdatedAt);

public sealed record ProjectPermissionExplainItemResponse(
    string PermissionKey,
    string Category,
    string CategoryLabel,
    string Label,
    string Description,
    PermissionRiskLevel RiskLevel,
    bool Allowed,
    PermissionDecisionSource Source,
    string Reason,
    bool InheritedAllowed,
    PermissionDecisionSource InheritedSource,
    string InheritedReason,
    PermissionEffect? OverrideEffect,
    string? OverrideReason,
    Guid? SchemeId,
    string? SchemeName,
    AclRole? EffectiveProjectRole,
    IReadOnlyList<string> MatchedGroups);

public sealed record ProjectPermissionExplainResponse(
    Guid ProjectId,
    Guid PrincipalId,
    ProjectVisibility Visibility,
    bool IsPrivateGuardActive,
    bool IsProjectOwner,
    Guid? EffectiveSchemeId,
    string EffectiveSchemeName,
    AclRole? EffectiveProjectRole,
    IReadOnlyList<string> MemberGroupNames,
    IReadOnlyList<ProjectPermissionExplainItemResponse> Items);

public sealed record AuthzAuditEventResponse(
    Guid Id,
    Guid WorkspaceId,
    Guid? ActorPrincipalId,
    string? ActorDisplayName,
    string TargetType,
    Guid TargetId,
    string Action,
    string SummaryJson,
    DateTimeOffset CreatedAt);

public sealed record RbacOperationResult<T>(
    bool Succeeded,
    int StatusCode,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static RbacOperationResult<T> Ok(T value) => new(true, 200, value);
    public static RbacOperationResult<T> Created(T value) => new(true, 201, value);
    public static RbacOperationResult<T> Fail(int statusCode, string code, string message) => new(false, statusCode, default, code, message);
}
