using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Abstractions.Extensibility;

public sealed record TransitionGuardContext(
    Guid TaskId,
    Guid ProjectId,
    Guid ActorPrincipalId,
    Guid FromStateId,
    StateCategory FromCategory,
    Guid ToStateId,
    StateCategory ToCategory,
    TaskResolution Resolution,
    string? SummaryMarkdown,
    int UnresolvedBlockerCount);

public sealed record TransitionGuardResult(bool Allowed, string? Reason = null)
{
    public static TransitionGuardResult Allow() => new(true);
    public static TransitionGuardResult Deny(string reason) => new(false, reason);
}

public interface ITransitionGuard
{
    string Key { get; }
    ValueTask<TransitionGuardResult> EvaluateAsync(TransitionGuardContext context, CancellationToken ct = default);
}
