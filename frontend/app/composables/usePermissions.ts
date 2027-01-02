import type { ProjectItem, TaskDetail, WorkspaceItem } from '../types/atlas'

export const ATLAS_PERMISSIONS = {
  workspaceView: 'workspace.view',
  workspaceEdit: 'workspace.edit',
  workspaceDelete: 'workspace.delete',
  workspaceMembersView: 'workspace.members.view',
  workspaceMembersManage: 'workspace.members.manage',
  workspaceGroupsManage: 'workspace.groups.manage',
  workspaceSchemesView: 'workspace.schemes.view',
  workspaceSchemesManage: 'workspace.schemes.manage',
  workspaceAuditView: 'workspace.audit.view',
  workspaceWorkflowsManage: 'workspace.workflows.manage',
  workspaceLabelsManage: 'workspace.labels.manage',
  workspaceProjectsCreate: 'workspace.projects.create',
  workspaceCyclesManage: 'workspace.cycles.manage',
  workspaceViewsManageShared: 'workspace.views.manage_shared',

  projectView: 'project.view',
  projectEdit: 'project.edit',
  projectDelete: 'project.delete',
  projectAccessView: 'project.access.view',
  projectAccessManage: 'project.access.manage',
  taskCreate: 'task.create',
  taskEdit: 'task.edit',
  taskDelete: 'task.delete',
  taskMount: 'task.mount',
  taskLinksManage: 'task.links.manage',
  taskComment: 'task.comment',
  attachmentView: 'attachment.view',
  attachmentUpload: 'attachment.upload',
  attachmentDelete: 'attachment.delete',
  starMapView: 'starmap.view',
  starMapRefresh: 'starmap.refresh'
} as const

export type AtlasPermissionKey = typeof ATLAS_PERMISSIONS[keyof typeof ATLAS_PERMISSIONS]

export function hasWorkspacePermission(
  workspace: Pick<WorkspaceItem, 'myPermissions' | 'myRole'> | null | undefined,
  permissionKey: string
): boolean {
  if (!workspace) return false
  if (Array.isArray(workspace.myPermissions)) {
    return workspace.myPermissions.includes(permissionKey)
  }
  // 兼容离线缓存尚未包含 myPermissions 字段时的安全降级
  const role = workspace.myRole
  if (role === 'Owner') return true
  if (role === 'Admin') {
    return permissionKey !== ATLAS_PERMISSIONS.workspaceDelete
  }
  if (role === 'Member') {
    return (
      permissionKey === ATLAS_PERMISSIONS.workspaceView
      || permissionKey === ATLAS_PERMISSIONS.workspaceMembersView
      || permissionKey === ATLAS_PERMISSIONS.workspaceSchemesView
      || permissionKey === ATLAS_PERMISSIONS.workspaceProjectsCreate
    )
  }
  return permissionKey === ATLAS_PERMISSIONS.workspaceView
}

export function hasProjectPermission(
  project: Pick<ProjectItem, 'myPermissions'> | null | undefined,
  permissionKey: string
): boolean {
  if (!project || !Array.isArray(project.myPermissions)) return false
  return project.myPermissions.includes(permissionKey)
}

export function hasTaskPermission(
  task: Pick<TaskDetail, 'myPermissions'> | null | undefined,
  permissionKey: string
): boolean {
  if (!task || !Array.isArray(task.myPermissions)) return false
  return task.myPermissions.includes(permissionKey)
}

export function usePermissions() {
  return {
    permissions: ATLAS_PERMISSIONS,
    hasWorkspacePermission,
    hasProjectPermission,
    hasTaskPermission
  }
}
