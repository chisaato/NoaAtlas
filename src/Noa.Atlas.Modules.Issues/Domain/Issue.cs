namespace Noa.Atlas.Modules.Issues.Domain;

public enum IssueStatus
{
    Backlog = 0,
    Todo = 1,
    InProgress = 2,
    InReview = 3,
    Done = 4,
    Canceled = 5
}

public enum IssuePriority
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Urgent = 4
}

public sealed class Issue
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ProjectId { get; set; }

    // 人类可读编号，例如 ENG-1
    public required string Identifier { get; set; }

    public required string Title { get; set; }

    public string? Description { get; set; }

    public IssueStatus Status { get; set; } = IssueStatus.Todo;

    public IssuePriority Priority { get; set; } = IssuePriority.Medium;

    // 看板列内排序权重，便于前端拖拽重排
    public double SortOrder { get; set; } = 1000;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Project? Project { get; set; }
}
