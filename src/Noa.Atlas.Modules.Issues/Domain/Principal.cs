using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Domain;

public sealed class Principal
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public PrincipalType Type { get; set; }
    public required string DisplayName { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public UserProfile? UserProfile { get; set; }
    public GroupProfile? GroupProfile { get; set; }
}

public sealed class UserProfile
{
    public Guid PrincipalId { get; set; }
    public required string Username { get; set; }
    public string? Email { get; set; }
    public PrincipalKind Kind { get; set; } = PrincipalKind.Human;
    public string? AvatarUrl { get; set; }
    public string? PasswordHash { get; set; }
    public bool IsInstanceAdmin { get; set; }
    public bool IsDisabled { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? Principal { get; set; }
}

public sealed class GroupProfile
{
    public Guid PrincipalId { get; set; }
    public Guid? WorkspaceId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? Principal { get; set; }
    public Workspace? Workspace { get; set; }
    public List<GroupMember> Members { get; set; } = [];
}

public sealed class GroupMember
{
    public Guid GroupId { get; set; }
    public Guid MemberId { get; set; }
    public string Role { get; set; } = "MEMBER";

    public GroupProfile? Group { get; set; }
    public Principal? Member { get; set; }
}

public sealed class ApiToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PrincipalId { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    public required string TokenPrefix { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? Principal { get; set; }
}

public sealed class AclEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PrincipalId { get; set; }
    public string ResourceType { get; set; } = "Project";
    public Guid ResourceId { get; set; }
    public AclRole Role { get; set; } = AclRole.Member;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Principal? Principal { get; set; }
}
