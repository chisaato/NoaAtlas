import type { ProjectItem } from '../types/atlas'
import {
  getWorkspaceProjectSettingsPath,
  getWorkspaceSettingsPath
} from './workspaceRoutes'

export interface ScopedNavItem {
  label: string
  to: string
  icon: string
  badge?: string | number
  exact?: boolean
}

export type SettingsContentWidth = 'full' | '7xl' | '5xl' | '4xl'

export interface ScopedNavGroup {
  label?: string
  items: ScopedNavItem[]
}

export const SETTINGS_WORKSPACE_PATH = '/settings/workspace'
export const SETTINGS_WORKSPACE_MEMBERS_PATH = '/settings/workspace/members'
export const SETTINGS_WORKSPACE_PERMISSIONS_PATH = '/settings/workspace/permissions'
export const SETTINGS_WORKSPACE_WORKFLOWS_PATH = '/settings/workspace/workflows'
export const SETTINGS_WORKSPACE_LABELS_PATH = '/settings/workspace/labels'
export const SETTINGS_PROJECTS_PATH = '/settings/projects'
export const SETTINGS_ACCOUNT_PATH = '/settings/account'
export const SETTINGS_ACCOUNT_APPEARANCE_PATH = '/settings/account/appearance'
export const SETTINGS_ACCOUNT_SESSIONS_PATH = '/settings/account/sessions'
export const SETTINGS_ACCOUNT_TOKENS_PATH = '/settings/account/tokens'

export const STORAGE_PATH = '/storage'
export const STORAGE_CACHE_PATH = '/storage/cache'
export const STORAGE_INSPECTOR_PATH = '/storage/inspector'

export const ADMIN_AUTH_PATH = '/admin'
export const ADMIN_USERS_PATH = '/admin/users'
export const ADMIN_INVITES_PATH = '/admin/invites'
export const ADMIN_LINK_TYPES_PATH = '/admin/link-types'

export function getProjectSettingsPath(projectId: string, workspaceId?: string | null): string {
  if (workspaceId) {
    return getWorkspaceProjectSettingsPath(workspaceId, projectId)
  }
  return `${SETTINGS_PROJECTS_PATH}/${encodeURIComponent(projectId)}`
}

export function getProjectAccessSettingsPath(projectId: string, workspaceId?: string | null): string {
  if (workspaceId) {
    return getWorkspaceProjectSettingsPath(workspaceId, projectId, 'access')
  }
  return `${getProjectSettingsPath(projectId)}/access`
}

export function getProjectWorkflowSettingsPath(projectId: string, workspaceId?: string | null): string {
  if (workspaceId) {
    return getWorkspaceProjectSettingsPath(workspaceId, projectId, 'workflow')
  }
  return `${getProjectSettingsPath(projectId)}/workflow`
}

export function getProjectLabelsSettingsPath(projectId: string, workspaceId?: string | null): string {
  if (workspaceId) {
    return getWorkspaceProjectSettingsPath(workspaceId, projectId, 'labels')
  }
  return `${getProjectSettingsPath(projectId)}/labels`
}

export function getWorkspaceSettingsNavPath(
  workspaceId?: string | null,
  sub?: 'members' | 'permissions' | 'workflows' | 'labels'
): string {
  if (workspaceId) {
    return getWorkspaceSettingsPath(workspaceId, sub)
  }
  if (sub === 'members') return SETTINGS_WORKSPACE_MEMBERS_PATH
  if (sub === 'permissions') return SETTINGS_WORKSPACE_PERMISSIONS_PATH
  if (sub === 'workflows') return SETTINGS_WORKSPACE_WORKFLOWS_PATH
  if (sub === 'labels') return SETTINGS_WORKSPACE_LABELS_PATH
  return SETTINGS_WORKSPACE_PATH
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
