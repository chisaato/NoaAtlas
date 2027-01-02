export interface WorkspaceScopeProjectRef {
  id: string
  workspaceId: string
}

export interface WorkspaceScopeCycleRef {
  id: string
}

export function normalizeWorkspaceId(id?: string | null): string | null {
  if (!id) return null
  const trimmed = id.trim()
  return trimmed ? trimmed.toLowerCase() : null
}

export function isSameWorkspaceId(a?: string | null, b?: string | null): boolean {
  const normA = normalizeWorkspaceId(a)
  const normB = normalizeWorkspaceId(b)
  return Boolean(normA && normB && normA === normB)
}

export function isWorkspaceMetaSynced(params: {
  loaded: boolean
  metaWorkspaceId?: string | null
  activeWorkspaceId?: string | null
}): boolean {
  return params.loaded && isSameWorkspaceId(params.metaWorkspaceId, params.activeWorkspaceId)
}

export function isScopeValidForWorkspace(params: {
  scopeKind: 'project' | 'cycle'
  scopeId?: string
  workspaceId?: string | null
  projects: readonly WorkspaceScopeProjectRef[]
  cycles: readonly WorkspaceScopeCycleRef[]
}): boolean {
  if (!params.scopeId) return false
  if (params.scopeKind === 'project') {
    const project = params.projects.find(p => p.id === params.scopeId)
    if (!project) return false
    if (params.workspaceId && !isSameWorkspaceId(project.workspaceId, params.workspaceId)) {
      return false
    }
    return true
  }
  return params.cycles.some(c => c.id === params.scopeId)
}

export function canLoadWorkspaceFeed(params: {
  loaded: boolean
  metaWorkspaceId?: string | null
  activeWorkspaceId?: string | null
  scopeKind: 'project' | 'cycle'
  scopeId?: string
  displayMode: 'list' | 'board' | 'starmap'
  focusRoot?: string | null
  projects: readonly WorkspaceScopeProjectRef[]
  cycles: readonly WorkspaceScopeCycleRef[]
}): boolean {
  if (!isWorkspaceMetaSynced({
    loaded: params.loaded,
    metaWorkspaceId: params.metaWorkspaceId,
    activeWorkspaceId: params.activeWorkspaceId
  })) {
    return false
  }
  if (params.displayMode === 'starmap' && Boolean(params.focusRoot)) {
    return true
  }
  return isScopeValidForWorkspace({
    scopeKind: params.scopeKind,
    scopeId: params.scopeId,
    workspaceId: params.activeWorkspaceId,
    projects: params.projects,
    cycles: params.cycles
  })
}
