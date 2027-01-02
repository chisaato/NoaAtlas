using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed record TaskActorContext(
    Guid? CreatorPrincipalId,
    Guid? AssigneePrincipalId);

public sealed record PermissionEvaluationResult(
    bool Allowed,
    string PermissionKey,
    PermissionDecisionSource Source,
    string Reason,
    Guid? SchemeId = null,
    string? SchemeName = null,
    string? MatchedSubject = null,
    AclRole? EffectiveProjectRole = null,
    WorkspaceRole? EffectiveWorkspaceRole = null);

public sealed record ProjectPermissionExplainItem(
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

public sealed record ProjectPermissionExplainResult(
    Guid ProjectId,
    Guid PrincipalId,
    ProjectVisibility Visibility,
    bool IsPrivateGuardActive,
    bool IsProjectOwner,
    Guid? EffectiveSchemeId,
    string EffectiveSchemeName,
    AclRole? EffectiveProjectRole,
    IReadOnlyList<string> MemberGroupNames,
    IReadOnlyList<ProjectPermissionExplainItem> Items);

public interface IPermissionEvaluator
{
    Task<PermissionEvaluationResult> EvaluateWorkspaceAsync(
        Guid principalId,
        Guid workspaceId,
        string permissionKey,
        CancellationToken ct = default);

    Task<PermissionEvaluationResult> EvaluateProjectAsync(
        Guid principalId,
        Guid projectId,
        string permissionKey,
        TaskActorContext? taskActor = null,
        CancellationToken ct = default);

    Task<PermissionEvaluationResult> EvaluateTaskAsync(
        Guid principalId,
        TaskItem task,
        string permissionKey,
        CancellationToken ct = default);

    Task<HashSet<Guid>> GetProjectsWithPermissionAsync(
        Guid principalId,
        string permissionKey,
        Guid? workspaceId = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetEffectiveWorkspacePermissionsAsync(
        Guid principalId,
        Guid workspaceId,
        CancellationToken ct = default);

    Task<IReadOnlyList<string>> GetEffectiveProjectPermissionsAsync(
        Guid principalId,
        Guid projectId,
        CancellationToken ct = default);

    Task<Dictionary<Guid, IReadOnlyList<string>>> GetEffectiveProjectPermissionsBatchAsync(
        Guid principalId,
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default);

    Task<Dictionary<Guid, (Guid? EffectiveSchemeId, string EffectiveSchemeName)>> GetEffectiveProjectSchemesBatchAsync(
        IReadOnlyCollection<Guid> projectIds,
        CancellationToken ct = default);

    Task<ProjectPermissionExplainResult?> ExplainProjectPermissionsAsync(
        Guid projectId,
        Guid targetPrincipalId,
        CancellationToken ct = default);
}
