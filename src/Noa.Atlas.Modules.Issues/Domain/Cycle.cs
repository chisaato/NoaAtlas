using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Cycle
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }
    public Guid OwnerPrincipalId { get; set; }
    public required string Name { get; set; }
    public string? Goal { get; set; }
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public Principal? OwnerPrincipal { get; set; }
    public List<CycleTask> Tasks { get; set; } = [];
}

public sealed class CycleTask
{
    public Guid CycleId { get; set; }
    public Guid TaskId { get; set; }
    public double SortOrder { get; set; } = 1000d;

    public Cycle? Cycle { get; set; }
    public TaskItem? Task { get; set; }
}

public sealed class SavedView
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }
    public Guid OwnerPrincipalId { get; set; }
    public required string Name { get; set; }
    public string Jql { get; set; } = string.Empty;
    public ViewDisplayType DisplayType { get; set; } = ViewDisplayType.List;
    public string ColumnAxis { get; set; } = "category";
    public string SwimlaneAxis { get; set; } = "none";
    public string Density { get; set; } = "standard";
    public bool IsPinned { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public Principal? OwnerPrincipal { get; set; }
}
