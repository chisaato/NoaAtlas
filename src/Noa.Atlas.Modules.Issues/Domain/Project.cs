using Microsoft.EntityFrameworkCore;
using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Project
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }
    public Guid? ParentId { get; set; }

    // PostgreSQL ltree 物化路径（节点使用无横杠 32 位 hex，确保符合 [A-Za-z0-9_] 约束）
    public LTree Path { get; set; }

    public required string Name { get; set; }
    public string? Description { get; set; }
    public string? AgentInstructions { get; set; }

    // 可空：留空时向上继承最近带前缀祖先；个人隐性项目也可不设前缀，仅使用全局 #number
    public string? KeyPrefix { get; set; }
    public int SeqCounter { get; set; }

    // 可空：留空时沿 ltree 向上继承最近祖先的工作流方案（或工作区默认工作流）
    public Guid? WorkflowId { get; set; }

    // 可空：留空时沿 ltree 向上继承最近祖先或工作区默认标签集
    public Guid? LabelSetId { get; set; }

    // 可空：留空时沿 ltree 向上继承最近祖先或工作区默认权限方案
    public Guid? PermissionSchemeId { get; set; }

    // 隐性轻量项目：用于个人杂事、速记板默认落点
    public bool IsImplicit { get; set; }
    public ProjectVisibility Visibility { get; set; } = ProjectVisibility.Private;
    public Guid OwnerPrincipalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public Project? Parent { get; set; }
    public List<Project> Children { get; set; } = [];
    public Workflow? Workflow { get; set; }
    public LabelSet? LabelSet { get; set; }
    public PermissionScheme? PermissionScheme { get; set; }
    public Principal? OwnerPrincipal { get; set; }
    public List<TaskItem> OwnedTasks { get; set; } = [];
    public List<ProjectTask> MountedTasks { get; set; } = [];
    public List<ProjectPermissionOverride> PermissionOverrides { get; set; } = [];

    public static string ToLTreeLabel(Guid id) => $"p{id:N}";
}
