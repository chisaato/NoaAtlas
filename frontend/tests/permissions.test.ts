import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  ATLAS_PERMISSIONS,
  hasProjectPermission,
  hasTaskPermission,
  hasWorkspacePermission
} from '../app/composables/usePermissions'
import {
  getWorkspaceSettingsNavPath,
  SETTINGS_WORKSPACE_PERMISSIONS_PATH
} from '../app/utils/settingsNav'
import { getWorkspaceSettingsPath } from '../app/utils/workspaceRoutes'

function readAppFile(relPath: string): string {
  return readFileSync(resolve(import.meta.dirname, '..', 'app', relPath), 'utf8')
}

describe('Phase 2 RBAC permissions & scalable UI', () => {
  it('prefers backend-issued myPermissions on workspace, project and task', () => {
    const ws = { myRole: 'Member' as const, myPermissions: [ATLAS_PERMISSIONS.workspaceView] }
    expect(hasWorkspacePermission(ws, ATLAS_PERMISSIONS.workspaceView)).toBe(true)
    expect(hasWorkspacePermission(ws, ATLAS_PERMISSIONS.workspaceSchemesView)).toBe(false)

    const project = { myPermissions: [ATLAS_PERMISSIONS.projectView, ATLAS_PERMISSIONS.taskCreate] }
    expect(hasProjectPermission(project, ATLAS_PERMISSIONS.taskCreate)).toBe(true)
    expect(hasProjectPermission(project, ATLAS_PERMISSIONS.projectEdit)).toBe(false)
    expect(hasProjectPermission(null, ATLAS_PERMISSIONS.projectView)).toBe(false)

    const task = { myPermissions: [ATLAS_PERMISSIONS.taskEdit] }
    expect(hasTaskPermission(task, ATLAS_PERMISSIONS.taskEdit)).toBe(true)
    expect(hasTaskPermission(task, ATLAS_PERMISSIONS.taskComment)).toBe(false)
  })

  it('falls back safely when workspace myPermissions is absent', () => {
    expect(hasWorkspacePermission({ myRole: 'Owner' }, ATLAS_PERMISSIONS.workspaceDelete)).toBe(true)
    expect(hasWorkspacePermission({ myRole: 'Admin' }, ATLAS_PERMISSIONS.workspaceDelete)).toBe(false)
    expect(hasWorkspacePermission({ myRole: 'Admin' }, ATLAS_PERMISSIONS.workspaceSchemesManage)).toBe(true)
    expect(hasWorkspacePermission({ myRole: 'Guest' }, ATLAS_PERMISSIONS.workspaceSchemesView)).toBe(false)
  })

  it('builds explicit /w/[wsId]/settings/workspace/permissions routes', () => {
    expect(SETTINGS_WORKSPACE_PERMISSIONS_PATH).toBe('/settings/workspace/permissions')
    expect(getWorkspaceSettingsPath('ws-123', 'permissions')).toBe('/w/ws-123/settings/workspace/permissions')
    expect(getWorkspaceSettingsNavPath('ws-123', 'permissions')).toBe('/w/ws-123/settings/workspace/permissions')
    expect(getWorkspaceSettingsNavPath(undefined, 'permissions')).toBe('/settings/workspace/permissions')
  })

  it('wires permission schemes nav and anti-checkerboard editor components cleanly', () => {
    const shell = readAppFile('components/WorkspaceSettingsShell.vue')
    expect(shell).toContain('权限方案')
    expect(shell).toContain("hasWorkspacePermission(activeWorkspace.value, ATLAS_PERMISSIONS.workspaceSchemesView)")

    const permPage = readAppFile('pages/w/[wsId]/settings/workspace/permissions.vue')
    expect(permPage).toContain('PermissionSchemeEditor')
    expect(permPage).toContain('AuthzAuditSlideover')
    expect(permPage).toContain('变更记录')
    expect(permPage).not.toContain('#actions')
    expect(permPage).not.toContain('审计日志')

    const auditSlideover = readAppFile('components/AuthzAuditSlideover.vue')
    expect(auditSlideover).toContain('变更记录')
    expect(auditSlideover).not.toContain('审计日志')

    const accessPage = readAppFile('pages/w/[wsId]/settings/projects/[id]/access.vue')
    expect(accessPage).toContain('ProjectPermissionSchemeSection')
    expect(accessPage).toContain('ProjectGrantAccessModal')
    expect(accessPage).toContain('ProjectMemberPermissionsDrawer')
    expect(accessPage).toContain('AuthzAuditSlideover')
    expect(accessPage).toContain('用户组')
    expect(accessPage).toContain('权限诊断')
    expect(accessPage).toContain('工作区继承')
    expect(accessPage).toContain('变更记录')
    expect(accessPage).not.toContain('审计日志')
    expect(accessPage).not.toContain('#actions')

    const schemeSection = readAppFile('components/ProjectPermissionSchemeSection.vue')
    expect(schemeSection).toContain('PROJECT_VISIBILITY_OPTIONS')
    expect(schemeSection).toContain('api.updateProject')
    expect(schemeSection).toContain('保存策略')

    const projectGeneralPage = readAppFile('pages/w/[wsId]/settings/projects/[id]/index.vue')
    expect(projectGeneralPage).toContain('getProjectAccessSettingsPath')
    expect(projectGeneralPage).toContain('前往共享与授权修改')
    expect(projectGeneralPage).not.toContain('PROJECT_VISIBILITY_OPTIONS')

    const memberDrawer = readAppFile('components/ProjectMemberPermissionsDrawer.vue')
    expect(memberDrawer).toContain('切换成员')
    expect(memberDrawer).not.toContain('Specific Wins')
    expect(memberDrawer).not.toContain('审计日志')

    const membersPage = readAppFile('pages/w/[wsId]/settings/workspace/members.vue')
    expect(membersPage).toContain('WorkspaceGroupsSection')
    expect(membersPage).toContain('memberQuery')
    expect(membersPage).not.toContain('manualPrincipalId')

    const ruleList = readAppFile('components/PermissionRuleList.vue')
    expect(ruleList).toContain('seenCategories')
    expect(ruleList).toContain('isAutoExpanded')

    const schemeEditor = readAppFile('components/PermissionSchemeEditor.vue')
    expect(schemeEditor).toContain('PermissionSchemeMatrix')
    expect(schemeEditor).toContain('权限总览')
    expect(schemeEditor).toContain('isDirty')

    const schemeMatrix = readAppFile('components/PermissionSchemeMatrix.vue')
    expect(schemeMatrix).toContain('UPopover')
    expect(schemeMatrix).toContain('全部展开')
    expect(schemeMatrix).toContain('全部折叠')
    expect(schemeMatrix).toContain('set-rule')
  })
})
