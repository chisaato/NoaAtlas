using Noa.Atlas.Abstractions.Domain;

namespace Noa.Atlas.Modules.Issues.Features.AuthAcl.Permissions;

public sealed record PermissionDefinition(
    string Key,
    PermissionScope Scope,
    string Category,
    string CategoryLabel,
    string Label,
    string Description,
    PermissionRiskLevel RiskLevel,
    WorkspaceRole[] DefaultWorkspaceRoles,
    AclRole[] StandardProjectRoles);

public static class PermissionCatalog
{
    public static readonly IReadOnlyList<PermissionDefinition> All =
    [
        // Workspace 级权限（14 项）
        new(AtlasPermissions.WorkspaceView, PermissionScope.Workspace, "workspace_core", "空间基础", "访问工作空间", "查看工作空间基本信息与获授权的资源列表。", PermissionRiskLevel.Low, [WorkspaceRole.Guest, WorkspaceRole.Member, WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceEdit, PermissionScope.Workspace, "workspace_core", "空间基础", "编辑工作空间", "修改工作空间名称、描述与默认工作流。", PermissionRiskLevel.Medium, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceDelete, PermissionScope.Workspace, "workspace_core", "空间基础", "删除工作空间", "永久删除整个工作空间及其下属数据。", PermissionRiskLevel.High, [WorkspaceRole.Owner], []),

        new(AtlasPermissions.WorkspaceMembersView, PermissionScope.Workspace, "workspace_people", "成员与用户组", "查看成员与用户组", "查看空间成员名录、角色及用户组列表。", PermissionRiskLevel.Low, [WorkspaceRole.Member, WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceMembersManage, PermissionScope.Workspace, "workspace_people", "成员与用户组", "管理成员与角色", "邀请、移除工作空间成员或调整成员角色。", PermissionRiskLevel.High, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceGroupsManage, PermissionScope.Workspace, "workspace_people", "成员与用户组", "管理用户组", "创建、编辑、删除用户组并维护组成员关系。", PermissionRiskLevel.Medium, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),

        new(AtlasPermissions.WorkspaceSchemesView, PermissionScope.Workspace, "workspace_authz", "权限与审计", "查看权限方案", "查看系统预设与本空间的权限方案模板。", PermissionRiskLevel.Low, [WorkspaceRole.Member, WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceSchemesManage, PermissionScope.Workspace, "workspace_authz", "权限与审计", "管理权限方案", "创建、复制、编辑、删除或设置默认权限方案。", PermissionRiskLevel.High, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceAuditView, PermissionScope.Workspace, "workspace_authz", "权限与审计", "查看权限审计日志", "查阅空间内权限方案、用户组、ACL 与特例变更记录。", PermissionRiskLevel.Medium, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),

        new(AtlasPermissions.WorkspaceWorkflowsManage, PermissionScope.Workspace, "workspace_resources", "空间资产与模板", "管理工作流模板", "维护本空间的工作流状态与流转规则。", PermissionRiskLevel.Medium, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceLabelsManage, PermissionScope.Workspace, "workspace_resources", "空间资产与模板", "管理标签集模板", "维护本空间的标签集与标签定义。", PermissionRiskLevel.Medium, [WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceProjectsCreate, PermissionScope.Workspace, "workspace_resources", "空间资产与模板", "创建项目", "在工作空间下新建根项目或子项目。", PermissionRiskLevel.Medium, [WorkspaceRole.Member, WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceCyclesManage, PermissionScope.Workspace, "workspace_resources", "空间资产与模板", "管理迭代周期", "创建、更新、删除迭代并调整迭代任务。", PermissionRiskLevel.Medium, [WorkspaceRole.Member, WorkspaceRole.Admin, WorkspaceRole.Owner], []),
        new(AtlasPermissions.WorkspaceViewsManageShared, PermissionScope.Workspace, "workspace_resources", "空间资产与模板", "管理共享视图", "创建、修改或删除空间级共享视图。", PermissionRiskLevel.Medium, [WorkspaceRole.Member, WorkspaceRole.Admin, WorkspaceRole.Owner], []),

        // Project 级权限（16 项）
        new(AtlasPermissions.ProjectView, PermissionScope.Project, "project_governance", "项目治理", "浏览项目与任务", "查看项目详情、任务列表、任务正文与活动流。", PermissionRiskLevel.Low, [], [AclRole.Viewer, AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.ProjectEdit, PermissionScope.Project, "project_governance", "项目治理", "编辑项目设置", "修改项目信息、可见性、前缀、工作流、标签集与权限方案绑定。", PermissionRiskLevel.Medium, [], [AclRole.Admin]),
        new(AtlasPermissions.ProjectDelete, PermissionScope.Project, "project_governance", "项目治理", "删除项目", "永久删除项目及其关联数据。", PermissionRiskLevel.High, [], [AclRole.Admin]),
        new(AtlasPermissions.ProjectAccessView, PermissionScope.Project, "project_governance", "项目治理", "查看授权列表", "查看项目协作者、用户组、个人特例与权限诊断 Trace。", PermissionRiskLevel.Low, [], [AclRole.Admin]),
        new(AtlasPermissions.ProjectAccessManage, PermissionScope.Project, "project_governance", "项目治理", "管理共享与特例", "增删项目协作者/用户组 ACL，并配置个人显式覆盖规则。", PermissionRiskLevel.High, [], [AclRole.Admin]),

        new(AtlasPermissions.TaskCreate, PermissionScope.Project, "task_ops", "任务操作", "创建任务", "在项目下创建新任务或子任务。", PermissionRiskLevel.Low, [], [AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.TaskEdit, PermissionScope.Project, "task_ops", "任务操作", "编辑任务", "修改任务标题、正文、状态、优先级、负责人与标签。", PermissionRiskLevel.Low, [], [AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.TaskDelete, PermissionScope.Project, "task_ops", "任务操作", "删除任务", "永久删除项目下的任务。", PermissionRiskLevel.High, [], [AclRole.Admin]),
        new(AtlasPermissions.TaskMount, PermissionScope.Project, "task_ops", "任务操作", "挂载跨项目任务", "将任务挂载到其他项目或解除挂载。", PermissionRiskLevel.Medium, [], [AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.TaskLinksManage, PermissionScope.Project, "task_ops", "任务操作", "管理任务关联", "新增或移除阻塞、关联、重复等任务依赖边。", PermissionRiskLevel.Low, [], [AclRole.Member, AclRole.Admin]),

        new(AtlasPermissions.TaskComment, PermissionScope.Project, "collab_attachments", "协作与附件", "发表评论", "在任务活动流中发表评论或回复。", PermissionRiskLevel.Low, [], [AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.AttachmentView, PermissionScope.Project, "collab_attachments", "协作与附件", "查看与下载附件", "浏览任务/项目附件列表并下载文件内容。", PermissionRiskLevel.Low, [], [AclRole.Viewer, AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.AttachmentUpload, PermissionScope.Project, "collab_attachments", "协作与附件", "上传附件", "向任务或项目上传图片与文件附件。", PermissionRiskLevel.Medium, [], [AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.AttachmentDelete, PermissionScope.Project, "collab_attachments", "协作与附件", "删除附件", "删除任务或项目下的已上传附件。", PermissionRiskLevel.High, [], [AclRole.Member, AclRole.Admin]),

        new(AtlasPermissions.StarMapView, PermissionScope.Project, "starmap", "视图与星图", "查看星图", "查看项目及关联任务的星图拓扑视图。", PermissionRiskLevel.Low, [], [AclRole.Viewer, AclRole.Member, AclRole.Admin]),
        new(AtlasPermissions.StarMapRefresh, PermissionScope.Project, "starmap", "视图与星图", "刷新星图快照", "手动触发星图概览快照重算。", PermissionRiskLevel.Medium, [], [AclRole.Member, AclRole.Admin])
    ];

    public static readonly IReadOnlyDictionary<string, PermissionDefinition> ByKey =
        All.ToDictionary(p => p.Key, StringComparer.Ordinal);

    public static readonly IReadOnlyList<PermissionDefinition> WorkspacePermissions =
        All.Where(p => p.Scope == PermissionScope.Workspace).ToList();

    public static readonly IReadOnlyList<PermissionDefinition> ProjectPermissions =
        All.Where(p => p.Scope == PermissionScope.Project).ToList();

    public static bool IsValidKey(string key) => ByKey.ContainsKey(key);

    public static bool IsValidProjectPermission(string key) =>
        ByKey.TryGetValue(key, out var def) && def.Scope == PermissionScope.Project;

    public static bool IsValidWorkspacePermission(string key) =>
        ByKey.TryGetValue(key, out var def) && def.Scope == PermissionScope.Workspace;

    public static IReadOnlyList<string> GetWorkspaceRolePermissions(WorkspaceRole role) =>
        WorkspacePermissions
            .Where(p => p.DefaultWorkspaceRoles.Contains(role))
            .Select(p => p.Key)
            .ToList();

    public static bool HasWorkspaceRolePermission(WorkspaceRole role, string permissionKey) =>
        ByKey.TryGetValue(permissionKey, out var def)
        && def.Scope == PermissionScope.Workspace
        && def.DefaultWorkspaceRoles.Contains(role);
}
