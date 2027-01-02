import { AtlasApiError, extractApiErrorMessage } from '../utils/authClient'
import type {
  AclRole,
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  PrincipalLookupItem,
  ProjectAclItem,
  ProjectAclUpsertResult,
  ProjectItem,
  ProjectLabelSetMigrationPreview,
  ProjectStarStatus,
  ProjectVisibility,
  ProjectWorkflowMigrationPreview,
  SavedViewItem,
  StarredProjectItem,
  ViewDisplayType,
  WorkspaceItem,
  WorkspaceMemberItem,
  WorkspaceRole
} from '../types/atlas'
import type { AtlasTransport } from './transport'

export interface JqlValidationResult {
  valid: boolean
  error?: string
  line?: number
  column?: number
  fields: string[]
}

export function createWorkspacesApi(transport: AtlasTransport) {
  const { request } = transport

  return {
    // --- 工作区 ---
    listWorkspaces: () => request<WorkspaceItem[]>('/api/workspaces'),
    createWorkspace: (payload: { name: string; description?: string | null }) =>
      request<WorkspaceItem>('/api/workspaces', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    getWorkspace: (id: string) =>
      request<WorkspaceItem>(`/api/workspaces/${encodeURIComponent(id)}`),
    updateWorkspace: (
      id: string,
      payload: { name?: string | null; description?: string | null }
    ) =>
      request<WorkspaceItem>(`/api/workspaces/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    setDefaultWorkspace: (id: string) =>
      request<WorkspaceItem>(`/api/workspaces/${encodeURIComponent(id)}/default`, {
        method: 'PUT'
      }),
    deleteWorkspace: (id: string) =>
      request<void>(`/api/workspaces/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),
    listWorkspaceMembers: (id: string) =>
      request<WorkspaceMemberItem[]>(`/api/workspaces/${encodeURIComponent(id)}/members`),
    upsertWorkspaceMember: (id: string, principalId: string, payload: { role: WorkspaceRole }) =>
      request<WorkspaceMemberItem>(
        `/api/workspaces/${encodeURIComponent(id)}/members/${encodeURIComponent(principalId)}`,
        {
          method: 'PUT',
          body: JSON.stringify(payload)
        }
      ),
    removeWorkspaceMember: (id: string, principalId: string) =>
      request<void>(
        `/api/workspaces/${encodeURIComponent(id)}/members/${encodeURIComponent(principalId)}`,
        {
          method: 'DELETE'
        }
      ),

    // --- 成员与项目 ---
    getMe: () => request<PrincipalContext>('/api/me'),
    listPrincipals: () => request<PrincipalItem[]>('/api/principals'),
    lookupPrincipal: async (q: string): Promise<PrincipalLookupItem | null> => {
      const trimmed = q.trim()
      const normalized = trimmed.startsWith('@') && trimmed.indexOf('@', 1) === -1
        ? trimmed.slice(1).trim()
        : trimmed
      if (!normalized) return null
      try {
        return await request<PrincipalLookupItem>(`/api/principals/lookup?q=${encodeURIComponent(normalized)}`)
      } catch (err) {
        if (err instanceof AtlasApiError && err.status === 404) {
          return null
        }
        throw err
      }
    },

    listProjects: () => request<ProjectItem[]>('/api/projects'),
    listStarredProjects: () => request<StarredProjectItem[]>('/api/projects/starred'),
    createProject: (payload: {
      name: string
      keyPrefix?: string | null
      description?: string | null
      parentId?: string | null
      workflowId?: string | null
      isImplicit?: boolean
      visibility?: ProjectVisibility
      agentInstructions?: string | null
    }) =>
      request<ProjectItem>('/api/projects', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    updateProject: (
      id: string,
      payload: {
        name?: string
        description?: string
        keyPrefix?: string
        clearKeyPrefix?: boolean
        isImplicit?: boolean
        visibility?: ProjectVisibility
        workflowId?: string
        clearWorkflowId?: boolean
        agentInstructions?: string
        clearAgentInstructions?: boolean
      }
    ) =>
      request<ProjectItem>(`/api/projects/${id}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    listProjectAcl: (projectId: string) => request<ProjectAclItem[]>(`/api/projects/${projectId}/acl`),
    upsertProjectAcl: (
      projectId: string,
      payload: { principalId: string; role: AclRole; autoAddWorkspaceGuest?: boolean }
    ) =>
      request<ProjectAclUpsertResult>(`/api/projects/${projectId}/acl`, {
        method: 'PUT',
        body: JSON.stringify(payload)
      }),
    deleteProjectAcl: (projectId: string, principalId: string) =>
      request<void>(`/api/projects/${projectId}/acl/${principalId}`, {
        method: 'DELETE'
      }),
    starProject: (projectId: string) =>
      request<ProjectStarStatus>(`/api/projects/${encodeURIComponent(projectId)}/star`, {
        method: 'PUT'
      }),
    unstarProject: (projectId: string) =>
      request<ProjectStarStatus>(`/api/projects/${encodeURIComponent(projectId)}/star`, {
        method: 'DELETE'
      }),

    // --- 项目模板切换预览与 Jira 式原子迁移 ---
    previewProjectWorkflowMigration: (projectId: string, targetWorkflowId?: string | null) => {
      const qs = new URLSearchParams()
      if (targetWorkflowId) qs.set('targetWorkflowId', targetWorkflowId)
      const query = qs.toString()
      return request<ProjectWorkflowMigrationPreview>(
        `/api/projects/${encodeURIComponent(projectId)}/workflow-migration-preview${query ? `?${query}` : ''}`
      )
    },
    applyProjectWorkflow: (
      projectId: string,
      payload: { targetWorkflowId?: string | null; stateMappings?: Record<string, string> | null }
    ) =>
      request<ProjectItem>(`/api/projects/${encodeURIComponent(projectId)}/workflow`, {
        method: 'POST',
        body: JSON.stringify({
          targetWorkflowId: payload.targetWorkflowId ?? null,
          stateMappings: payload.stateMappings ?? null
        })
      }),
    previewProjectLabelSetMigration: (projectId: string, targetLabelSetId?: string | null) => {
      const qs = new URLSearchParams()
      if (targetLabelSetId) qs.set('targetLabelSetId', targetLabelSetId)
      const query = qs.toString()
      return request<ProjectLabelSetMigrationPreview>(
        `/api/projects/${encodeURIComponent(projectId)}/label-set-migration-preview${query ? `?${query}` : ''}`
      )
    },
    applyProjectLabelSet: (
      projectId: string,
      payload: { targetLabelSetId?: string | null; labelMappings?: Record<string, string | null> | null }
    ) =>
      request<ProjectItem>(`/api/projects/${encodeURIComponent(projectId)}/label-set`, {
        method: 'POST',
        body: JSON.stringify({
          targetLabelSetId: payload.targetLabelSetId ?? null,
          labelMappings: payload.labelMappings ?? null
        })
      }),

    // --- Cycle 与 SavedView ---
    listCycles: () => request<CycleItem[]>('/api/cycles'),
    createCycle: (payload: { name: string; goal?: string; startsAt?: string; endsAt?: string; isActive?: boolean }) =>
      request<CycleItem>('/api/cycles', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    addTaskToCycle: (cycleId: string, taskIdOrKey: string) =>
      request<void>(`/api/cycles/${cycleId}/tasks`, {
        method: 'POST',
        body: JSON.stringify({ taskIdOrKey })
      }),
    removeTaskFromCycle: (cycleId: string, idOrKey: string) =>
      request<void>(`/api/cycles/${cycleId}/tasks/${encodeURIComponent(idOrKey)}`, {
        method: 'DELETE'
      }),

    listViews: () => request<SavedViewItem[]>('/api/views'),
    createView: (payload: {
      name: string
      jql?: string
      displayType?: ViewDisplayType
      columnAxis?: string
      swimlaneAxis?: string
      density?: string
      isPinned?: boolean
    }) =>
      request<SavedViewItem>('/api/views', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    deleteView: (id: string) =>
      request<void>(`/api/views/${id}`, {
        method: 'DELETE'
      }),

    validateJql: async (jql: string): Promise<JqlValidationResult> => {
      try {
        return await request<JqlValidationResult>('/api/jql/validate', {
          method: 'POST',
          body: JSON.stringify({ jql })
        })
      } catch (err) {
        if (err instanceof AtlasApiError && err.status === 400) {
          const body = typeof err.body === 'object' && err.body !== null ? (err.body as Record<string, unknown>) : null
          return {
            valid: false,
            error: extractApiErrorMessage(err.body, 'JQL 语法有误'),
            line: typeof body?.line === 'number' ? body.line : undefined,
            column: typeof body?.column === 'number' ? body.column : undefined,
            fields: Array.isArray(body?.fields)
              ? body.fields.filter((f): f is string => typeof f === 'string')
              : []
          }
        }
        throw err
      }
    }
  }
}
