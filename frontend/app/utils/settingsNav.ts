import type { ProjectItem, WorkspaceItem, WorkspaceMemberItem, WorkspaceRole } from '~/types/atlas'

export interface ScopedNavItem {
  label: string
  to: string
  icon: string
  badge?: string | number
  exact?: boolean
}

export interface ScopedNavGroup {
  label?: string
  items: ScopedNavItem[]
}

export const SETTINGS_WORKSPACE_PATH = '/settings/workspace'
export const SETTINGS_WORKSPACE_MEMBERS_PATH = '/settings/workspace/members'
export const SETTINGS_PROJECTS_PATH = '/settings/projects'
export const SETTINGS_ACCOUNT_PATH = '/settings/account'
export const SETTINGS_ACCOUNT_SESSIONS_PATH = '/settings/account/sessions'
export const SETTINGS_ACCOUNT_TOKENS_PATH = '/settings/account/tokens'

export const ADMIN_AUTH_PATH = '/admin'
export const ADMIN_USERS_PATH = '/admin/users'
export const ADMIN_INVITES_PATH = '/admin/invites'
export const ADMIN_LINK_TYPES_PATH = '/admin/link-types'

export const WORKSPACE_SLUG_REGEX = /^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$/

export function getProjectSettingsPath(projectId: string): string {
  return `${SETTINGS_PROJECTS_PATH}/${encodeURIComponent(projectId)}`
}

export function getProjectAccessSettingsPath(projectId: string): string {
  return `${getProjectSettingsPath(projectId)}/access`
}

export function isProjectWorkflowOverridden(project?: Pick<ProjectItem, 'workflowId'> | null): boolean {
  return Boolean(project?.workflowId)
}

export function isProjectPrefixOverridden(project?: Pick<ProjectItem, 'keyPrefix'> | null): boolean {
  return Boolean(project?.keyPrefix?.trim())
}

export function resolveProjectByParam(projects: ProjectItem[], rawParam: string): ProjectItem | null {
  const normalized = rawParam.trim()
  if (!normalized) return null
  const lower = normalized.toLowerCase()

  const byId = projects.find(p => p.id.toLowerCase() === lower)
  if (byId) return byId

  const byPrefix = projects.find(p => p.keyPrefix && p.keyPrefix.trim().toLowerCase() === lower)
  return byPrefix ?? null
}

export function validateWorkspaceSlug(raw: string): string | null {
  const trimmed = raw.trim()
  if (!trimmed) return null
  if (trimmed.length > 64) {
    return 'Slug 长度不能超过 64 个字符'
  }
  if (!WORKSPACE_SLUG_REGEX.test(trimmed)) {
    return 'Slug 仅支持小写字母、数字与连字符，且不能以连字符开头或结尾'
  }
  return null
}

export function canManageWorkspaceRole(role?: WorkspaceRole | null): boolean {
  return role === 'Owner' || role === 'Admin'
}

export function canDeleteWorkspace(workspace?: Pick<WorkspaceItem, 'myRole' | 'isDefault'> | null): boolean {
  return workspace?.myRole === 'Owner' && !workspace.isDefault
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
