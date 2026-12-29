using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    // 全局自增数字 ID（#42），便于网页 URL、Markdown 与 Git 引用
    public long Number { get; set; }

    // 所属工作空间（冗余与 Project.WorkspaceId 保持一致，支撑 Workspace 级短 ID 唯一索引）
    public Guid WorkspaceId { get; set; }

    // 所属主项目（用户选中的项目/子项目/隐性项目）
    public Guid ProjectId { get; set; }

    // 编号命名空间项目（若主项目无前缀，则指向发出 seq_num 的祖先项目）
    public Guid NamespaceProjectId { get; set; }
    public int SeqNum { get; set; }

    // 可变更可读短 ID（例如 ENG-12），当项目与祖先均无前缀时可为空
    public string? ShortKey { get; set; }

    public Guid? ParentTaskId { get; set; }
    public Guid StateId { get; set; }
    public TaskResolution Resolution { get; set; } = TaskResolution.None;

    public required string Title { get; set; }
    public string? DescriptionMd { get; set; }
    public string? Emoji { get; set; }
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    public double SortOrder { get; set; } = 1000d;

    public Guid? AssigneePrincipalId { get; set; }
    public Guid CreatorPrincipalId { get; set; }
    public string MetadataJson { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAt { get; set; }

    public Project? Project { get; set; }
    public Project? NamespaceProject { get; set; }
    public TaskItem? ParentTask { get; set; }
    public List<TaskItem> ChildTasks { get; set; } = [];
    public WorkflowState? State { get; set; }
    public Principal? AssigneePrincipal { get; set; }
    public Principal? CreatorPrincipal { get; set; }
    public List<ProjectTask> ProjectLinks { get; set; } = [];
    public List<TaskKeyAlias> KeyAliases { get; set; } = [];
    public List<CycleTask> CycleLinks { get; set; } = [];
    public List<TaskItemLabel> LabelLinks { get; set; } = [];
}

public sealed class ProjectTask
{
    public Guid ProjectId { get; set; }
    public Guid TaskId { get; set; }

    public Project? Project { get; set; }
    public TaskItem? Task { get; set; }
}

public sealed class TaskKeyAlias
{
    public Guid WorkspaceId { get; set; }
    public required string OldKey { get; set; }
    public Guid TaskId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public TaskItem? Task { get; set; }
}

public sealed class TaskLinkTypeDefinition
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Key { get; set; }
    public required string Name { get; set; }
    public required string OutwardLabel { get; set; }
    public required string InwardLabel { get; set; }
    public TaskLinkSemantics Semantics { get; set; } = TaskLinkSemantics.Directed;
    public bool EnforceAcyclic { get; set; }
    public bool IsSystem { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string Color { get; set; } = "#64748b";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class TaskLink
{
    public Guid SourceTaskId { get; set; }
    public Guid TargetTaskId { get; set; }
    public Guid LinkTypeDefinitionId { get; set; }
    public TaskLinkType LinkType { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public TaskItem? SourceTask { get; set; }
    public TaskItem? TargetTask { get; set; }
    public TaskLinkTypeDefinition? LinkTypeDefinition { get; set; }
}

public sealed class TaskActivity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TaskId { get; set; }
    public Guid ActorPrincipalId { get; set; }
    public required string Action { get; set; }
    public string? Field { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? DetailMd { get; set; }
    public bool IsAgentSummary { get; set; }
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public TaskItem? Task { get; set; }
    public Principal? ActorPrincipal { get; set; }
}
