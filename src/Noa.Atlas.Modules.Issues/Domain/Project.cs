namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Project
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    // 项目短标识，例如 ENG / OPS，用于拼接 Issue 编号（ENG-1）
    public required string Key { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public int NextIssueNumber { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<Issue> Issues { get; set; } = [];
}
