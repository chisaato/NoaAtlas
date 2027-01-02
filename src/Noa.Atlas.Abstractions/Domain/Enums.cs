namespace Noa.Atlas.Abstractions.Domain;

public enum PrincipalType
{
    User = 0,
    Group = 1
}

public enum PrincipalKind
{
    Human = 0,
    Agent = 1
}

public enum ProjectVisibility
{
    Private = 0,
    Shared = 1,
    Workspace = 2
}

public enum AclRole
{
    Viewer = 0,
    Member = 1,
    Admin = 2
}

public enum WorkspaceRole
{
    Guest = 0,
    Member = 1,
    Admin = 2,
    Owner = 3
}

public enum SignupPolicy
{
    Disabled = 0,
    InviteOnly = 1,
    Open = 2
}

public enum StateCategory
{
    Open = 0,
    Active = 1,
    Closed = 2
}

public enum TaskResolution
{
    None = 0,
    Completed = 1,
    Canceled = 2,
    NotPlanned = 3,
    Duplicate = 4
}

public enum TaskPriority
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Urgent = 4
}

public enum TaskLinkType
{
    Blocks = 0,
    RelatesTo = 1,
    Duplicates = 2
}

public enum TaskLinkSemantics
{
    Blocking = 0,
    Directed = 1,
    Symmetric = 2,
    Duplicate = 3
}

public enum TaskLinkDirection
{
    Outward = 0,
    Inward = 1,
    Symmetric = 2
}

public enum ViewDisplayType
{
    List = 0,
    Board = 1,
    Swimlane = 2,
    Constellation = 3
}

public enum StarMapSnapshotStatus
{
    Queued = 0,
    Running = 1,
    Ready = 2,
    Failed = 3
}

public enum PermissionScope
{
    Workspace = 0,
    Project = 1
}

public enum PermissionSubjectType
{
    ProjectRole = 0,
    Group = 1,
    TaskActor = 2
}

public enum PermissionEffect
{
    Allow = 1,
    Deny = 2
}

public enum PermissionRiskLevel
{
    Low = 0,
    Medium = 1,
    High = 2
}

public enum PermissionDecisionSource
{
    NotWorkspaceMember = 0,
    PrivateProjectGuard = 1,
    ProjectOwner = 2,
    UserOverrideAllow = 3,
    UserOverrideDeny = 4,
    SchemeGroupDeny = 5,
    SchemeGroupAllow = 6,
    SchemeActorDeny = 7,
    SchemeActorAllow = 8,
    SchemeRoleDeny = 9,
    SchemeRoleAllow = 10,
    WorkspaceRoleAllow = 11,
    WorkspaceRoleDeny = 12,
    DefaultDeny = 13
}
