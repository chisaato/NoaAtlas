namespace Noa.Atlas.Abstractions.Domain;

public static class AtlasPermissions
{
    // Workspace 级权限（14 项）
    public const string WorkspaceView = "workspace.view";
    public const string WorkspaceEdit = "workspace.edit";
    public const string WorkspaceDelete = "workspace.delete";
    public const string WorkspaceMembersView = "workspace.members.view";
    public const string WorkspaceMembersManage = "workspace.members.manage";
    public const string WorkspaceGroupsManage = "workspace.groups.manage";
    public const string WorkspaceSchemesView = "workspace.schemes.view";
    public const string WorkspaceSchemesManage = "workspace.schemes.manage";
    public const string WorkspaceWorkflowsManage = "workspace.workflows.manage";
    public const string WorkspaceLabelsManage = "workspace.labels.manage";
    public const string WorkspaceProjectsCreate = "workspace.projects.create";
    public const string WorkspaceCyclesManage = "workspace.cycles.manage";
    public const string WorkspaceViewsManageShared = "workspace.views.manage_shared";
    public const string WorkspaceAuditView = "workspace.audit.view";

    // Project 级权限（16 项）
    public const string ProjectView = "project.view";
    public const string ProjectEdit = "project.edit";
    public const string ProjectDelete = "project.delete";
    public const string ProjectAccessView = "project.access.view";
    public const string ProjectAccessManage = "project.access.manage";
    public const string TaskCreate = "task.create";
    public const string TaskEdit = "task.edit";
    public const string TaskDelete = "task.delete";
    public const string TaskMount = "task.mount";
    public const string TaskLinksManage = "task.links.manage";
    public const string TaskComment = "task.comment";
    public const string AttachmentView = "attachment.view";
    public const string AttachmentUpload = "attachment.upload";
    public const string AttachmentDelete = "attachment.delete";
    public const string StarMapView = "starmap.view";
    public const string StarMapRefresh = "starmap.refresh";
}
