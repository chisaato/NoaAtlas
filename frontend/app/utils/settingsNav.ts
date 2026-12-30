import type { ProjectItem } from '../types/atlas'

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

export function getProjectSettingsPath(projectId: string): string {
  return `${SETTINGS_PROJECTS_PATH}/${encodeURIComponent(projectId)}`
}

export function getProjectAccessSettingsPath(projectId: string): string {
  return `${getProjectSettingsPath(projectId)}/access`
}

export function getProjectWorkflowSettingsPath(projectId: string): string {
  return `${getProjectSettingsPath(projectId)}/workflow`
}

export function getProjectLabelsSettingsPath(projectId: string): string {
  return `${getProjectSettingsPath(projectId)}/labels`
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
