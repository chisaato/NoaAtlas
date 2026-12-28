using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class StarMapSnapshot
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string ScopeKey { get; set; } = string.Empty;
    public Guid WorkspaceId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? CycleId { get; set; }
    public Guid PrincipalId { get; set; }
    public bool IsInstanceAdmin { get; set; }
    public int WindowDays { get; set; }
    public bool IncludeClosed { get; set; }
    public int MaxNodes { get; set; }
    public StarMapSnapshotStatus Status { get; set; } = StarMapSnapshotStatus.Queued;
    public string? PayloadJson { get; set; }
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset LastAccessedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? LastError { get; set; }
}
