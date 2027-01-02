using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string? Description { get; set; }
    public Guid OwnerPrincipalId { get; set; }
    public Guid? DefaultWorkflowId { get; set; }
    public Guid? DefaultPermissionSchemeId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? OwnerPrincipal { get; set; }
    public Workflow? DefaultWorkflow { get; set; }
    public PermissionScheme? DefaultPermissionScheme { get; set; }
    public List<WorkspaceMember> Members { get; set; } = [];
    public List<Project> Projects { get; set; } = [];
    public List<Cycle> Cycles { get; set; } = [];
    public List<SavedView> SavedViews { get; set; } = [];
    public List<Workflow> Workflows { get; set; } = [];
    public List<LabelSet> LabelSets { get; set; } = [];
    public List<PermissionScheme> PermissionSchemes { get; set; } = [];
    public List<GroupProfile> Groups { get; set; } = [];
}

public sealed class WorkspaceMember
{
    public Guid WorkspaceId { get; set; }
    public Guid PrincipalId { get; set; }
    public WorkspaceRole Role { get; set; } = WorkspaceRole.Member;
    public bool IsDefault { get; set; }
    public Guid? InvitedByPrincipalId { get; set; }
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public Principal? Principal { get; set; }
    public Principal? InvitedByPrincipal { get; set; }
}
