export type WorkspaceSettingsSubPage = 'members' | 'permissions' | 'workflows' | 'labels'
export type ProjectSettingsSubPage = 'access' | 'workflow' | 'labels'

export function extractWorkspaceIdFromParam(raw: unknown): string | null {
  if (typeof raw === 'string') {
    const trimmed = raw.trim()
    return trimmed ? trimmed : null
  }
  if (Array.isArray(raw)) {
    for (const item of raw) {
      if (typeof item === 'string' && item.trim()) {
        return item.trim()
      }
    }
  }
  return null
}

export function getWorkspacePath(wsId: string): string {
  return `/w/${encodeURIComponent(wsId)}`
}

export function getWorkspaceProjectsPath(wsId: string): string {
  return `${getWorkspacePath(wsId)}/projects`
}

export function getWorkspaceTaskPath(wsId: string, taskKeyOrId: string): string {
  return `${getWorkspacePath(wsId)}/tasks/${encodeURIComponent(taskKeyOrId)}`
}

export function getWorkspaceNewTaskPath(wsId: string): string {
  return `${getWorkspacePath(wsId)}/tasks/new`
}

export function getWorkspaceSettingsPath(
  wsId: string,
  sub?: WorkspaceSettingsSubPage
): string {
  const base = `${getWorkspacePath(wsId)}/settings/workspace`
  return sub ? `${base}/${sub}` : base
}

export function getWorkspaceProjectsIndexSettingsPath(wsId: string): string {
  return `${getWorkspacePath(wsId)}/settings/projects`
}

export function getWorkspaceProjectSettingsPath(
  wsId: string,
  projectId: string,
  sub?: ProjectSettingsSubPage
): string {
  const base = `${getWorkspacePath(wsId)}/settings/projects/${encodeURIComponent(projectId)}`
  return sub ? `${base}/${sub}` : base
}
