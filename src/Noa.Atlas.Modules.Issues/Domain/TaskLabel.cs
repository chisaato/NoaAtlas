namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class LabelSet
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }

    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public List<TaskLabel> Labels { get; set; } = [];
}

public sealed class TaskLabel
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }
    public Guid LabelSetId { get; set; }

    public required string Name { get; set; }
    public string Color { get; set; } = "#64748b";
    public string? Description { get; set; }
    public string? GroupKey { get; set; }
    public string? GroupName { get; set; }
    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public LabelSet? LabelSet { get; set; }
    public List<TaskItemLabel> TaskLinks { get; set; } = [];
}

public sealed class TaskItemLabel
{
    public Guid TaskItemId { get; set; }
    public Guid LabelId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public TaskItem? TaskItem { get; set; }
    public TaskLabel? Label { get; set; }
}
