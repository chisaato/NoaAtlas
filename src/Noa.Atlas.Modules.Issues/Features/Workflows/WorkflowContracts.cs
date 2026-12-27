using Microsoft.AspNetCore.Http;
using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Workflows;

public sealed record WorkflowStateResponse(
    Guid Id,
    string Name,
    StateCategory Category,
    string Color,
    int SortOrder,
    bool IsDefault);

public sealed record WorkflowTransitionResponse(
    Guid Id,
    Guid FromStateId,
    Guid ToStateId,
    string? Name);

public sealed record WorkflowResponse(
    Guid Id,
    Guid? WorkspaceId,
    string Key,
    string Name,
    string? Description,
    bool StrictTransitions,
    bool IsSystem,
    IReadOnlyList<WorkflowStateResponse> States,
    IReadOnlyList<WorkflowTransitionResponse>? Transitions = null,
    int UsageCount = 0,
    bool IsWorkspaceDefault = false);

public sealed record WorkflowStateInput(
    Guid? Id,
    string Name,
    StateCategory Category,
    string? Color = "#64748b",
    int SortOrder = 10,
    bool IsDefault = false,
    string? TempKey = null);

public sealed record WorkflowTransitionInput(
    Guid? FromStateId = null,
    Guid? ToStateId = null,
    string? FromTempKey = null,
    string? ToTempKey = null,
    string? Name = null);

public sealed record CreateWorkflowRequest(
    string Name,
    string? Key = null,
    string? Description = null,
    bool StrictTransitions = false,
    IReadOnlyList<WorkflowStateInput>? States = null,
    IReadOnlyList<WorkflowTransitionInput>? Transitions = null);

public sealed record CloneWorkflowRequest(
    string? Name = null,
    string? Key = null,
    string? Description = null);

public sealed record UpdateWorkflowRequest(
    string? Name = null,
    string? Description = null,
    bool ClearDescription = false,
    bool? StrictTransitions = null,
    IReadOnlyList<WorkflowStateInput>? States = null,
    IReadOnlyList<WorkflowTransitionInput>? Transitions = null,
    Dictionary<Guid, Guid>? RemovedStateMappings = null);

public sealed record WorkflowStateInUseItem(
    Guid StateId,
    string StateName,
    int TaskCount);

public sealed record WorkflowStateInUseConflictResponse(
    string Code,
    string Error,
    IReadOnlyList<WorkflowStateInUseItem> AffectedStates);

public sealed record WorkflowOperationResult<T>(
    int StatusCode,
    T? Value = default,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    WorkflowStateInUseConflictResponse? StateInUseConflict = null)
{
    public bool Succeeded => ErrorCode is null && StateInUseConflict is null;
    public static WorkflowOperationResult<T> Ok(T value, int statusCode = StatusCodes.Status200OK) => new(statusCode, value);
    public static WorkflowOperationResult<T> Fail(int statusCode, string code, string message) => new(statusCode, default, code, message);
}
