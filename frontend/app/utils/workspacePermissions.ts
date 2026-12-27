import type { WorkspaceItem, WorkspaceMemberItem, WorkspaceRole } from '../types/atlas'

export function canManageWorkspaceRole(role?: WorkspaceRole | null): boolean {
  return role === 'Owner' || role === 'Admin'
}

export function canDeleteWorkspace(workspace?: Pick<WorkspaceItem, 'myRole'> | null): boolean {
  // isDefault 已演进为用户个人默认工作区，Owner 可删除（后端会自动顺延默认空间，仅拦截实例共享默认空间或唯一工作空间）
  return workspace?.myRole === 'Owner'
}

export function canEditWorkspaceMember(
  myRole: WorkspaceRole,
  currentPrincipalId: string | null | undefined,
  member: Pick<WorkspaceMemberItem, 'principalId' | 'role'>
): boolean {
  if (myRole === 'Owner') {
    return member.principalId !== currentPrincipalId
  }
  if (myRole === 'Admin') {
    return member.role === 'Member' || member.role === 'Guest'
  }
  return false
}

export function getAssignableWorkspaceRoles(myRole: WorkspaceRole): WorkspaceRole[] {
  if (myRole === 'Owner') {
    return ['Owner', 'Admin', 'Member', 'Guest']
  }
  if (myRole === 'Admin') {
    return ['Member', 'Guest']
  }
  return []
}
