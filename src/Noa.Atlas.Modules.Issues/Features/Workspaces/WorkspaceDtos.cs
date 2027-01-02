using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Features.Workspaces;

public sealed record CreateWorkspaceRequest(
    string Name,
    string? Description = null);

public sealed record UpdateWorkspaceRequest(
    string? Name = null,
    string? Description = null);

public sealed record UpsertWorkspaceMemberRequest(WorkspaceRole Role);

public sealed record WorkspaceResponse(
    Guid Id,
    string Name,
    string? Description,
    bool IsDefault,
    Guid OwnerPrincipalId,
    WorkspaceRole MyRole,
    int MemberCount,
    int ProjectCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    Guid? DefaultPermissionSchemeId = null,
    IReadOnlyList<string>? MyPermissions = null);

public sealed record WorkspaceMemberResponse(
    Guid WorkspaceId,
    Guid PrincipalId,
    PrincipalType Type,
    string DisplayName,
    PrincipalKind? Kind,
    string? Username,
    string? Email,
    string? AvatarUrl,
    WorkspaceRole Role,
    Guid? InvitedByPrincipalId,
    DateTimeOffset JoinedAt);
