using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Workflow
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? WorkspaceId { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool StrictTransitions { get; set; }
    public bool IsSystem { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public List<WorkflowState> States { get; set; } = [];
    public List<WorkflowTransition> Transitions { get; set; } = [];
}

public sealed class WorkflowState
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkflowId { get; set; }
    public required string Name { get; set; }
    public StateCategory Category { get; set; }
    public string Color { get; set; } = "#6366f1";
    public int SortOrder { get; set; }
    public bool IsDefault { get; set; }

    public Workflow? Workflow { get; set; }
}

public sealed class WorkflowTransition
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkflowId { get; set; }
    public Guid FromStateId { get; set; }
    public Guid ToStateId { get; set; }
    public string? Name { get; set; }

    public Workflow? Workflow { get; set; }
    public WorkflowState? FromState { get; set; }
    public WorkflowState? ToState { get; set; }
}
