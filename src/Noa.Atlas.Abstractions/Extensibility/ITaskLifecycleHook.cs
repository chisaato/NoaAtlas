using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Abstractions.Extensibility;

public sealed record TaskLifecycleEvent(
    Guid TaskId,
    long TaskNumber,
    string? ShortKey,
    Guid ProjectId,
    Guid ActorPrincipalId,
    string Action,
    StateCategory? NewCategory = null,
    DateTimeOffset OccurredAt = default);

public interface ITaskLifecycleHook
{
    ValueTask OnTaskEventAsync(TaskLifecycleEvent evt, CancellationToken ct = default);
}

public interface IJqlFunctionContributor
{
    string FunctionName { get; }
    string Description { get; }
}
