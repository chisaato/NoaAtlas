import { describe, expect, it } from 'vitest'
import {
  extractWorkspaceIdFromParam,
  getWorkspaceNewTaskPath,
  getWorkspacePath,
  getWorkspaceProjectSettingsPath,
  getWorkspaceProjectsIndexSettingsPath,
  getWorkspaceProjectsPath,
  getWorkspaceSettingsPath,
  getWorkspaceTaskPath
} from '../app/utils/workspaceRoutes'
import {
  getProjectAccessSettingsPath,
  getProjectLabelsSettingsPath,
  getProjectSettingsPath,
  getProjectWorkflowSettingsPath,
  getWorkspaceSettingsNavPath
} from '../app/utils/settingsNav'

describe('workspaceRoutes', () => {
  const wsId = '0195a000-0000-7000-8000-000000000001'
  const projId = '0195a000-0000-7000-8000-000000000002'

  it('builds explicit workspace-scoped paths', () => {
    expect(getWorkspacePath(wsId)).toBe(`/w/${wsId}`)
    expect(getWorkspaceProjectsPath(wsId)).toBe(`/w/${wsId}/projects`)
    expect(getWorkspaceTaskPath(wsId, 'ATLAS-42')).toBe(`/w/${wsId}/tasks/ATLAS-42`)
    expect(getWorkspaceNewTaskPath(wsId)).toBe(`/w/${wsId}/tasks/new`)
    expect(getWorkspaceSettingsPath(wsId)).toBe(`/w/${wsId}/settings/workspace`)
    expect(getWorkspaceSettingsPath(wsId, 'members')).toBe(`/w/${wsId}/settings/workspace/members`)
    expect(getWorkspaceProjectsIndexSettingsPath(wsId)).toBe(`/w/${wsId}/settings/projects`)
    expect(getWorkspaceProjectSettingsPath(wsId, projId)).toBe(`/w/${wsId}/settings/projects/${projId}`)
    expect(getWorkspaceProjectSettingsPath(wsId, projId, 'access')).toBe(`/w/${wsId}/settings/projects/${projId}/access`)
  })

  it('encodes special characters in task keys and workspace IDs', () => {
    expect(getWorkspaceTaskPath('ws/1', 'A B')).toBe('/w/ws%2F1/tasks/A%20B')
  })

  it('extracts workspace ID from string or array route params', () => {
    expect(extractWorkspaceIdFromParam(wsId)).toBe(wsId)
    expect(extractWorkspaceIdFromParam(`  ${wsId}  `)).toBe(wsId)
    expect(extractWorkspaceIdFromParam(['', wsId])).toBe(wsId)
    expect(extractWorkspaceIdFromParam(undefined)).toBeNull()
    expect(extractWorkspaceIdFromParam('   ')).toBeNull()
  })

  it('builds settingsNav paths with and without workspaceId', () => {
    expect(getProjectSettingsPath(projId, wsId)).toBe(`/w/${wsId}/settings/projects/${projId}`)
    expect(getProjectAccessSettingsPath(projId, wsId)).toBe(`/w/${wsId}/settings/projects/${projId}/access`)
    expect(getProjectWorkflowSettingsPath(projId, wsId)).toBe(`/w/${wsId}/settings/projects/${projId}/workflow`)
    expect(getProjectLabelsSettingsPath(projId, wsId)).toBe(`/w/${wsId}/settings/projects/${projId}/labels`)
    expect(getProjectSettingsPath(projId)).toBe(`/settings/projects/${projId}`)

    expect(getWorkspaceSettingsNavPath(wsId, 'members')).toBe(`/w/${wsId}/settings/workspace/members`)
    expect(getWorkspaceSettingsNavPath(null, 'members')).toBe('/settings/workspace/members')
  })
})
