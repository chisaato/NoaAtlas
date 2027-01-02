import { existsSync, readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  ADMIN_AUTH_PATH,
  ADMIN_INVITES_PATH,
  ADMIN_LINK_TYPES_PATH,
  ADMIN_USERS_PATH,
  SETTINGS_ACCOUNT_APPEARANCE_PATH,
  SETTINGS_ACCOUNT_PATH,
  SETTINGS_ACCOUNT_SESSIONS_PATH,
  SETTINGS_ACCOUNT_TOKENS_PATH,
  SETTINGS_WORKSPACE_MEMBERS_PATH,
  SETTINGS_WORKSPACE_PATH,
  getProjectAccessSettingsPath,
  getProjectSettingsPath,
  isProjectPrefixOverridden,
  isProjectWorkflowOverridden,
  resolveProjectByParam
} from '../app/utils/settingsNav'
import {
  canDeleteWorkspace,
  canEditWorkspaceMember,
  canManageWorkspaceRole,
  getAssignableWorkspaceRoles
} from '../app/utils/workspacePermissions'
import { PROJECT_VISIBILITY_META, type ProjectItem } from '../app/types/atlas'

const FRONTEND_ROOT = resolve(import.meta.dirname, '..')

function makeProject(overrides: Partial<ProjectItem> = {}): ProjectItem {
  return {
    id: '01950000-0000-7000-8000-000000000001',
    name: 'NoaAtlas',
    slug: 'noa-atlas',
    description: null,
    keyPrefix: 'ATLAS',
    effectivePrefix: 'ATLAS',
    parentId: null,
    path: '/noa-atlas',
    ownerPrincipalId: '01950000-0000-7000-8000-000000000099',
    workflowId: '01950000-0000-7000-8000-000000000010',
    isImplicit: false,
    visibility: 'Workspace',
    taskCount: 12,
    createdAt: '2026-01-01T00:00:00Z',
    ...overrides
  }
}

describe('settingsNav helpers', () => {
  it('exposes scoped route constants and encoded project paths', () => {
    expect(SETTINGS_WORKSPACE_PATH).toBe('/settings/workspace')
    expect(SETTINGS_WORKSPACE_MEMBERS_PATH).toBe('/settings/workspace/members')
    expect(SETTINGS_ACCOUNT_PATH).toBe('/settings/account')
    expect(SETTINGS_ACCOUNT_APPEARANCE_PATH).toBe('/settings/account/appearance')
    expect(SETTINGS_ACCOUNT_SESSIONS_PATH).toBe('/settings/account/sessions')
    expect(SETTINGS_ACCOUNT_TOKENS_PATH).toBe('/settings/account/tokens')
    expect(ADMIN_AUTH_PATH).toBe('/admin')
    expect(ADMIN_USERS_PATH).toBe('/admin/users')
    expect(ADMIN_INVITES_PATH).toBe('/admin/invites')
    expect(ADMIN_LINK_TYPES_PATH).toBe('/admin/link-types')

    expect(getProjectSettingsPath('proj-1')).toBe('/settings/projects/proj-1')
    expect(getProjectSettingsPath('a/b')).toBe('/settings/projects/a%2Fb')
    expect(getProjectAccessSettingsPath('proj-1')).toBe('/settings/projects/proj-1/access')
    expect(getProjectAccessSettingsPath('a/b')).toBe('/settings/projects/a%2Fb/access')
  })

  it('detects project workflow and prefix override state', () => {
    expect(isProjectWorkflowOverridden({ workflowId: 'wf-1' })).toBe(true)
    expect(isProjectWorkflowOverridden({ workflowId: null })).toBe(false)
    expect(isProjectWorkflowOverridden(null)).toBe(false)

    expect(isProjectPrefixOverridden({ keyPrefix: 'ATLAS' })).toBe(true)
    expect(isProjectPrefixOverridden({ keyPrefix: '   ' })).toBe(false)
    expect(isProjectPrefixOverridden({ keyPrefix: null })).toBe(false)
    expect(isProjectPrefixOverridden(null)).toBe(false)
  })

  it('resolves project by UUID or case-insensitive keyPrefix', () => {
    const projects = [
      makeProject({ id: '01950000-0000-7000-8000-000000000001', keyPrefix: 'ATLAS' }),
      makeProject({ id: '01950000-0000-7000-8000-000000000002', keyPrefix: 'OPS', name: 'DevOps' })
    ]

    expect(resolveProjectByParam(projects, '01950000-0000-7000-8000-000000000002')?.name).toBe('DevOps')
    expect(resolveProjectByParam(projects, 'ops')?.id).toBe('01950000-0000-7000-8000-000000000002')
    expect(resolveProjectByParam(projects, 'ATLAS')?.id).toBe('01950000-0000-7000-8000-000000000001')
    expect(resolveProjectByParam(projects, 'missing')).toBeNull()
    expect(resolveProjectByParam(projects, '   ')).toBeNull()
  })

  it('computes workspace management permissions and assignable roles', () => {
    expect(canManageWorkspaceRole('Owner')).toBe(true)
    expect(canManageWorkspaceRole('Admin')).toBe(true)
    expect(canManageWorkspaceRole('Member')).toBe(false)
    expect(canManageWorkspaceRole('Guest')).toBe(false)
    expect(canManageWorkspaceRole(null)).toBe(false)

    expect(canDeleteWorkspace({ myRole: 'Owner' })).toBe(true)
    expect(canDeleteWorkspace({ myRole: 'Admin' })).toBe(false)
    expect(canDeleteWorkspace({ myRole: 'Member' })).toBe(false)

    expect(canEditWorkspaceMember('Owner', 'me', { principalId: 'me', role: 'Owner' })).toBe(false)
    expect(canEditWorkspaceMember('Owner', 'me', { principalId: 'other', role: 'Admin' })).toBe(true)
    expect(canEditWorkspaceMember('Admin', 'me', { principalId: 'other', role: 'Owner' })).toBe(false)
    expect(canEditWorkspaceMember('Admin', 'me', { principalId: 'other', role: 'Admin' })).toBe(false)
    expect(canEditWorkspaceMember('Admin', 'me', { principalId: 'other', role: 'Member' })).toBe(true)
    expect(canEditWorkspaceMember('Admin', 'me', { principalId: 'other', role: 'Guest' })).toBe(true)
    expect(canEditWorkspaceMember('Member', 'me', { principalId: 'other', role: 'Guest' })).toBe(false)

    expect(getAssignableWorkspaceRoles('Owner')).toEqual(['Owner', 'Admin', 'Member', 'Guest'])
    expect(getAssignableWorkspaceRoles('Admin')).toEqual(['Member', 'Guest'])
    expect(getAssignableWorkspaceRoles('Member')).toEqual([])
  })
})

describe('scoped settings and admin shell guards', () => {
  it('removes legacy mixed SettingsShell, QuickCaptureBar, and conflicting single-file routes', () => {
    expect(existsSync(resolve(FRONTEND_ROOT, 'app/components/SettingsShell.vue'))).toBe(false)
    expect(existsSync(resolve(FRONTEND_ROOT, 'app/components/QuickCaptureBar.vue'))).toBe(false)
    expect(existsSync(resolve(FRONTEND_ROOT, 'app/pages/settings/account.vue'))).toBe(false)
    expect(existsSync(resolve(FRONTEND_ROOT, 'app/pages/settings/projects/[id].vue'))).toBe(false)

    const indexPage = readFileSync(resolve(FRONTEND_ROOT, 'app/pages/w/[wsId]/index.vue'), 'utf8')
    expect(indexPage).not.toContain('QuickCaptureBar')
    expect(indexPage).not.toContain('effectiveWorkflow.name')

    // Feature 1（ATLAS-25）：工作区设置页无 Slug 输入框、提供个人默认切换；超管策略页提供新用户归属策略
    const wsSettingsPage = readFileSync(resolve(FRONTEND_ROOT, 'app/pages/w/[wsId]/settings/workspace/index.vue'), 'utf8')
    expect(wsSettingsPage).not.toContain('form.slug')
    expect(wsSettingsPage).toContain('handleSetDefaultWorkspace')
    const adminAuthPage = readFileSync(resolve(FRONTEND_ROOT, 'app/pages/admin/index.vue'), 'utf8')
    expect(adminAuthPage).toContain('localRegistrationPolicy')
    expect(adminAuthPage).toContain('oidcSignupPolicy')
    expect(adminAuthPage).not.toContain('workspaceOnboardingMode')
    expect(adminAuthPage).not.toContain('defaultSharedWorkspaceId')
  })

  it('keeps each of the 4 shells strictly isolated to its own scope', () => {
    const workspaceShell = readFileSync(resolve(FRONTEND_ROOT, 'app/components/WorkspaceSettingsShell.vue'), 'utf8')
    expect(workspaceShell).not.toContain('SETTINGS_ACCOUNT')
    expect(workspaceShell).not.toContain('/settings/account')
    expect(workspaceShell).not.toContain('SETTINGS_PROJECTS')
    expect(workspaceShell).not.toContain('/settings/projects')
    expect(workspaceShell).not.toContain('ADMIN_')
    expect(workspaceShell).not.toContain('/admin')

    const accountShell = readFileSync(resolve(FRONTEND_ROOT, 'app/components/AccountSettingsShell.vue'), 'utf8')
    expect(accountShell).toContain('SETTINGS_ACCOUNT_APPEARANCE_PATH')
    expect(accountShell).not.toContain('SETTINGS_WORKSPACE')
    expect(accountShell).not.toContain('/settings/workspace')
    expect(accountShell).not.toContain('SETTINGS_PROJECTS')
    expect(accountShell).not.toContain('/settings/projects')
    expect(accountShell).not.toContain('ADMIN_')
    expect(accountShell).not.toContain('/admin')

    const projectShell = readFileSync(resolve(FRONTEND_ROOT, 'app/components/ProjectSettingsShell.vue'), 'utf8')
    expect(projectShell).not.toContain('SETTINGS_WORKSPACE')
    expect(projectShell).not.toContain('/settings/workspace')
    expect(projectShell).not.toContain('SETTINGS_ACCOUNT')
    expect(projectShell).not.toContain('/settings/account')
    expect(projectShell).not.toContain('ADMIN_')
    expect(projectShell).not.toContain('/admin')

    const adminShell = readFileSync(resolve(FRONTEND_ROOT, 'app/components/AdminSettingsShell.vue'), 'utf8')
    expect(adminShell).not.toContain('SETTINGS_WORKSPACE')
    expect(adminShell).not.toContain('/settings/workspace')
    expect(adminShell).not.toContain('SETTINGS_PROJECTS')
    expect(adminShell).not.toContain('/settings/projects')
    expect(adminShell).not.toContain('SETTINGS_ACCOUNT')
    expect(adminShell).not.toContain('/settings/account')
  })

  it('uses AdminSettingsShell across all 4 admin pages', () => {
    const adminPages = [
      'app/pages/admin/index.vue',
      'app/pages/admin/users.vue',
      'app/pages/admin/invites.vue',
      'app/pages/admin/link-types.vue'
    ]
    for (const rel of adminPages) {
      const source = readFileSync(resolve(FRONTEND_ROOT, rel), 'utf8')
      expect(source, rel).toContain('<AdminSettingsShell')
    }
  })

  it('routes sidebar settings actions directly to dedicated pages', () => {
    const sidebar = readFileSync(resolve(FRONTEND_ROOT, 'app/components/WorkspaceSidebar.vue'), 'utf8')
    expect(sidebar).toContain('getWorkspaceSettingsNavPath')
    expect(sidebar).toContain('getProjectSettingsPath(proj.id, currentWorkspaceId)')
    expect(sidebar).not.toContain('manageWorkspace')
    expect(sidebar).not.toContain('openEditProject')
  })

  it('removes edit/manage modal wiring from workspace and task pages', () => {
    const pages = [
      'app/pages/w/[wsId]/index.vue',
      'app/pages/w/[wsId]/tasks/[id].vue',
      'app/pages/w/[wsId]/tasks/new.vue'
    ]
    for (const rel of pages) {
      const source = readFileSync(resolve(FRONTEND_ROOT, rel), 'utf8')
      expect(source, rel).not.toContain('mode="manage"')
      expect(source, rel).not.toContain('mode="edit"')
      expect(source, rel).not.toContain('openEditProject')
      expect(source, rel).not.toContain('openManageWorkspace')
      expect(source, rel).not.toContain('workspaceModalMode')
      expect(source, rel).not.toContain('projectModalMode')
    }
  })

  it('keeps ProjectVisibility copy aligned with ADR-0003 and wires #empty slot', () => {
    expect(PROJECT_VISIBILITY_META.Private.desc).toContain('既有 ACL 不生效')
    expect(PROJECT_VISIBILITY_META.Private.desc).not.toContain('与显式授权成员可见')
    expect(PROJECT_VISIBILITY_META.Workspace.desc).toContain('Guest')
    expect(PROJECT_VISIBILITY_META.Workspace.desc).not.toContain('所有成员均可浏览')

    const projectShell = readFileSync(resolve(FRONTEND_ROOT, 'app/components/ProjectSettingsShell.vue'), 'utf8')
    const projectsIndex = readFileSync(resolve(FRONTEND_ROOT, 'app/pages/w/[wsId]/settings/projects/index.vue'), 'utf8')
    expect(projectShell).toContain('<slot name="empty">')
    expect(projectsIndex).toContain('<template #empty>')
  })

  it('uses wide left-aligned layout without a duplicated mobile nav', () => {
    const layout = readFileSync(resolve(FRONTEND_ROOT, 'app/components/ScopedSettingsLayout.vue'), 'utf8')
    expect(layout).not.toContain('flatNavItems')
    expect(layout).not.toContain('mx-auto')
    expect(layout).toContain("contentMaxWidth: 'full'")
    expect(layout).toContain('max-w-7xl')
    const expected: Record<string, string> = {
      AdminSettingsShell: "contentMaxWidth: 'full'",
      WorkspaceSettingsShell: "contentMaxWidth: '7xl'",
      ProjectSettingsShell: "contentMaxWidth: '5xl'",
      AccountSettingsShell: "contentMaxWidth: '4xl'"
    }
    for (const [name, marker] of Object.entries(expected)) {
      const src = readFileSync(resolve(FRONTEND_ROOT, `app/components/${name}.vue`), 'utf8')
      expect(src).toContain(marker)
      expect(src).toContain(':content-max-width="contentMaxWidth"')
    }
  })
})
