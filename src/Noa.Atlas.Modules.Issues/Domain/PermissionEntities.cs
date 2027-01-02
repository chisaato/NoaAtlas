using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class PermissionScheme
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? WorkspaceId { get; set; }
    public string? Key { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public bool IsDefault { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public List<PermissionSchemeRule> Rules { get; set; } = [];
}

public sealed class PermissionSchemeRule
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PermissionSchemeId { get; set; }
    public required string PermissionKey { get; set; }
    public PermissionSubjectType SubjectType { get; set; }
    public string? SubjectKey { get; set; }
    public Guid? SubjectPrincipalId { get; set; }
    public PermissionEffect Effect { get; set; } = PermissionEffect.Allow;

    public PermissionScheme? PermissionScheme { get; set; }
    public Principal? SubjectPrincipal { get; set; }
}

public sealed class ProjectPermissionOverride
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public Guid PrincipalId { get; set; }
    public required string PermissionKey { get; set; }
    public PermissionEffect Effect { get; set; }
    public string? Reason { get; set; }
    public Guid? UpdatedByPrincipalId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Project? Project { get; set; }
    public Principal? Principal { get; set; }
    public Principal? UpdatedByPrincipal { get; set; }
}

public sealed class AuthzAuditEvent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WorkspaceId { get; set; }
    public Guid? ActorPrincipalId { get; set; }
    public required string TargetType { get; set; }
    public Guid TargetId { get; set; }
    public required string Action { get; set; }
    public string SummaryJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public Principal? ActorPrincipal { get; set; }
}
