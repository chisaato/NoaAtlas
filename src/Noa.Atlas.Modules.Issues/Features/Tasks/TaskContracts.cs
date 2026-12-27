using Noa.Atlas.Abstractions.Domain;
using Noa.Atlas.Modules.Issues.Features.Labels;

namespace Noa.Atlas.Modules.Issues.Features.Tasks;

public sealed record CreateTaskRequest(
    Guid? ProjectId,
    string? ProjectKey,
    string Title,
    string? DescriptionMd,
    string? Emoji,
    Guid? StateId,
    StateCategory? InitialCategory,
    TaskPriority Priority = TaskPriority.Medium,
    Guid? ParentTaskId = null,
    Guid? AssigneePrincipalId = null,
    Guid? CycleId = null,
    IReadOnlyList<Guid>? LabelIds = null);

public sealed record UpdateTaskRequest(
    string? Title,
    string? DescriptionMd,
    string? Emoji,
    Guid? StateId,
    StateCategory? TargetCategory,
    TaskResolution? Resolution,
    TaskPriority? Priority,
    double? SortOrder,
    Guid? AssigneePrincipalId,
    bool ClearAssignee = false,
    Guid? ParentTaskId = null,
    bool ClearParent = false,
    Guid? MoveToProjectId = null,
    string? NewShortKey = null,
    string? SummaryComment = null,
    bool IsAgentSummary = false,
    DateTimeOffset? ExpectedUpdatedAt = null,
    IReadOnlyList<Guid>? LabelIds = null,
    IReadOnlyList<Guid>? AddLabelIds = null,
    IReadOnlyList<Guid>? RemoveLabelIds = null);

public sealed record TaskContentConflictResponse(
    string Code,
    string Error,
    DateTimeOffset ServerUpdatedAt,
    string ServerTitle,
    string? ServerDescriptionMd,
    TaskDetailResponse Task);

public sealed record AddCommentRequest(string ContentMd, bool IsAgentSummary = false);

public sealed record JqlErrorResponse(
    string Code,
    string Error,
    int Line,
    int Column,
    IReadOnlyList<string> SupportedFields);

public sealed record TaskListItemResponse(
    Guid Id,
    long Number,
    string DisplayKey,
    Guid ProjectId,
    string ProjectName,
    string? ProjectPrefix,
    bool IsImplicitProject,
    Guid NamespaceProjectId,
    int SeqNum,
    string? ShortKey,
    Guid? ParentTaskId,
    string? ParentKey,
    Guid StateId,
    string StateName,
    StateCategory StateCategory,
    string StateColor,
    TaskResolution Resolution,
    string Title,
    string? DescriptionMd,
    string? Emoji,
    TaskPriority Priority,
    double SortOrder,
    Guid? AssigneePrincipalId,
    string? AssigneeName,
    PrincipalKind? AssigneeKind,
    Guid CreatorPrincipalId,
    int ChildTotal,
    int ChildDone,
    int UnresolvedBlockerCount,
    bool IsReady,
    IReadOnlyList<Guid> CycleIds,
    IReadOnlyList<Guid> MountedProjectIds,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt,
    IReadOnlyList<TaskLabelBadgeDto>? Labels = null);

public sealed record TaskChildSummaryResponse(
    Guid Id,
    long Number,
    string? ShortKey,
    string DisplayKey,
    string Title,
    string StateName,
    StateCategory StateCategory,
    string StateColor,
    TaskPriority Priority);

public sealed record TaskLinkDetailResponse(
    Guid SourceTaskId,
    string SourceKey,
    string SourceTitle,
    StateCategory SourceCategory,
    Guid TargetTaskId,
    string TargetKey,
    string TargetTitle,
    StateCategory TargetCategory,
    TaskLinkType LinkType,
    Guid LinkTypeDefinitionId,
    string LinkTypeKey,
    string LinkTypeName,
    TaskLinkSemantics Semantics,
    string OutwardLabel,
    string InwardLabel,
    string Color,
    TaskLinkDirection Direction,
    string PerspectiveLabel,
    Guid CounterpartTaskId,
    string CounterpartKey,
    string CounterpartTitle,
    StateCategory CounterpartCategory);

public sealed record TaskActivityResponse(
    Guid Id,
    Guid ActorPrincipalId,
    string ActorName,
    PrincipalKind? ActorKind,
    string Action,
    string? Field,
    string? OldValue,
    string? NewValue,
    string? DetailMd,
    bool IsAgentSummary,
    DateTimeOffset CreatedAt,
    string? CoAuthorType = null,
    string? CoAuthorName = null);

public sealed record TaskDetailResponse(
    Guid Id,
    long Number,
    string DisplayKey,
    Guid ProjectId,
    string? ProjectName,
    string? ProjectPrefix,
    bool IsImplicitProject,
    Guid NamespaceProjectId,
    int SeqNum,
    string? ShortKey,
    IReadOnlyList<string> Aliases,
    Guid? ParentTaskId,
    string? ParentKey,
    string? ParentTitle,
    Guid StateId,
    string? StateName,
    StateCategory? StateCategory,
    string? StateColor,
    TaskResolution Resolution,
    string Title,
    string? DescriptionMd,
    string? Emoji,
    TaskPriority Priority,
    double SortOrder,
    Guid? AssigneePrincipalId,
    string? AssigneeName,
    PrincipalKind? AssigneeKind,
    Guid CreatorPrincipalId,
    int ChildTotal,
    int ChildDone,
    int UnresolvedBlockerCount,
    bool IsReady,
    IReadOnlyList<Guid> CycleIds,
    IReadOnlyList<Guid> MountedProjectIds,
    IReadOnlyList<TaskChildSummaryResponse> Children,
    IReadOnlyList<TaskLinkDetailResponse> Links,
    IReadOnlyList<TaskActivityResponse> Activities,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt,
    bool ActivitiesHasMore = false,
    string? ActivitiesNextCursor = null,
    IReadOnlyList<TaskLabelBadgeDto>? Labels = null);

public sealed record TaskListPageResponse(
    IReadOnlyList<TaskListItemResponse> Items,
    string? NextCursor,
    bool HasMore,
    int? TotalCount = null);

public sealed record TaskActivityPageResponse(
    IReadOnlyList<TaskActivityResponse> Items,
    string? NextCursor,
    bool HasMore,
    int? TotalCount = null);

public sealed record TaskCommentResponse(
    Guid Id,
    Guid TaskId,
    Guid ActorPrincipalId,
    string ActorName,
    string Action,
    string? DetailMd,
    bool IsAgentSummary,
    DateTimeOffset CreatedAt,
    string? CoAuthorType = null,
    string? CoAuthorName = null);
