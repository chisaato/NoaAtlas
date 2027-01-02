using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Projects;

public sealed record CreateProjectRequest(
    string Name,
    string? KeyPrefix,
    string? Description,
    Guid? ParentId,
    Guid? WorkflowId,
    bool IsImplicit = false,
    ProjectVisibility Visibility = ProjectVisibility.Private,
    Guid? LabelSetId = null,
    string? AgentInstructions = null);

public sealed record UpdateProjectRequest(
    string? Name,
    string? Description,
    string? KeyPrefix,
    bool ClearKeyPrefix = false,
    bool? IsImplicit = null,
    ProjectVisibility? Visibility = null,
    Guid? WorkflowId = null,
    bool ClearWorkflowId = false,
    string? AgentInstructions = null,
    bool ClearAgentInstructions = false);

public sealed record UpsertAclRequest(Guid PrincipalId, AclRole Role, bool AutoAddWorkspaceGuest = false);

public sealed record ProjectAclItemResponse(
    Guid Id,
    Guid PrincipalId,
    string DisplayName,
    PrincipalKind? Kind,
    AclRole Role,
    DateTimeOffset CreatedAt,
    PrincipalType PrincipalType);

public sealed record ProjectAclUpsertResponse(
    Guid Id,
    Guid PrincipalId,
    Guid ResourceId,
    AclRole Role);

public sealed record ProjectWorkflowStateResponse(
    Guid Id,
    string Name,
    StateCategory Category,
    string Color,
    int SortOrder,
    bool IsDefault);

public sealed record ProjectWorkflowSummaryResponse(
    Guid Id,
    string Key,
    string Name,
    bool StrictTransitions,
    IReadOnlyList<ProjectWorkflowStateResponse> States);

public sealed record ProjectResponse(
    Guid Id,
    Guid WorkspaceId,
    Guid? ParentId,
    string Path,
    string Name,
    string? Description,
    string? KeyPrefix,
    string? EffectivePrefix,
    Guid? NamespaceProjectId,
    int SeqCounter,
    Guid? WorkflowId,
    ProjectWorkflowSummaryResponse EffectiveWorkflow,
    bool IsImplicit,
    ProjectVisibility Visibility,
    Guid OwnerPrincipalId,
    int TaskCount,
    DateTimeOffset CreatedAt,
    Guid? LabelSetId = null,
    Guid? EffectiveWorkflowId = null,
    Guid? EffectiveLabelSetId = null,
    string? AgentInstructions = null,
    string? EffectiveAgentInstructions = null,
    bool IsStarred = false,
    Guid? PermissionSchemeId = null,
    Guid? EffectivePermissionSchemeId = null,
    string? EffectivePermissionSchemeName = null,
    IReadOnlyList<string>? MyPermissions = null);
