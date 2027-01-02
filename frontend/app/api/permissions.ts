import type {
  AuthzAuditEventItem,
  PermissionCatalog,
  PermissionSchemeItem,
  PermissionSchemeRuleInput,
  ProjectPermissionExplain,
  ProjectPermissionOverrideInput,
  ProjectPermissionOverrideItem,
  ProjectPermissionSchemeBinding,
  WorkspaceGroupItem
} from '../types/atlas'
import type { AtlasTransport } from './transport'

export function createPermissionsApi(transport: AtlasTransport) {
  const { request } = transport

  return {
    getPermissionCatalog: () =>
      request<PermissionCatalog>('/api/permissions/catalog'),

    listPermissionSchemes: (workspaceId: string) =>
      request<PermissionSchemeItem[]>(`/api/workspaces/${encodeURIComponent(workspaceId)}/permission-schemes`),

    createPermissionScheme: (
      workspaceId: string,
      payload: {
        name: string
        description?: string | null
        rules?: PermissionSchemeRuleInput[] | null
      }
    ) =>
      request<PermissionSchemeItem>(`/api/workspaces/${encodeURIComponent(workspaceId)}/permission-schemes`, {
        method: 'POST',
        body: JSON.stringify({
          name: payload.name,
          description: payload.description ?? null,
          rules: payload.rules ?? null
        })
      }),

    clonePermissionScheme: (
      workspaceId: string,
      schemeId: string,
      payload?: { name?: string | null; description?: string | null }
    ) =>
      request<PermissionSchemeItem>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/permission-schemes/${encodeURIComponent(schemeId)}/clone`,
        {
          method: 'POST',
          body: JSON.stringify({
            name: payload?.name ?? null,
            description: payload?.description ?? null
          })
        }
      ),

    updatePermissionScheme: (
      workspaceId: string,
      schemeId: string,
      payload: {
        name?: string | null
        description?: string | null
        rules?: PermissionSchemeRuleInput[] | null
      }
    ) =>
      request<PermissionSchemeItem>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/permission-schemes/${encodeURIComponent(schemeId)}`,
        {
          method: 'PATCH',
          body: JSON.stringify(payload)
        }
      ),

    deletePermissionScheme: (workspaceId: string, schemeId: string) =>
      request<void>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/permission-schemes/${encodeURIComponent(schemeId)}`,
        { method: 'DELETE' }
      ),

    setDefaultPermissionScheme: (workspaceId: string, schemeId: string) =>
      request<PermissionSchemeItem>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/permission-schemes/${encodeURIComponent(schemeId)}/set-default`,
        { method: 'POST' }
      ),

    listWorkspaceGroups: (workspaceId: string) =>
      request<WorkspaceGroupItem[]>(`/api/workspaces/${encodeURIComponent(workspaceId)}/groups`),

    createWorkspaceGroup: (
      workspaceId: string,
      payload: {
        name: string
        description?: string | null
        memberPrincipalIds?: string[] | null
      }
    ) =>
      request<WorkspaceGroupItem>(`/api/workspaces/${encodeURIComponent(workspaceId)}/groups`, {
        method: 'POST',
        body: JSON.stringify({
          name: payload.name,
          description: payload.description ?? null,
          memberPrincipalIds: payload.memberPrincipalIds ?? null
        })
      }),

    updateWorkspaceGroup: (
      workspaceId: string,
      groupId: string,
      payload: { name?: string | null; description?: string | null }
    ) =>
      request<WorkspaceGroupItem>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/groups/${encodeURIComponent(groupId)}`,
        {
          method: 'PATCH',
          body: JSON.stringify(payload)
        }
      ),

    deleteWorkspaceGroup: (workspaceId: string, groupId: string) =>
      request<void>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/groups/${encodeURIComponent(groupId)}`,
        { method: 'DELETE' }
      ),

    addWorkspaceGroupMember: (workspaceId: string, groupId: string, principalId: string) =>
      request<WorkspaceGroupItem>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/groups/${encodeURIComponent(groupId)}/members/${encodeURIComponent(principalId)}`,
        { method: 'PUT' }
      ),

    removeWorkspaceGroupMember: (workspaceId: string, groupId: string, principalId: string) =>
      request<void>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/groups/${encodeURIComponent(groupId)}/members/${encodeURIComponent(principalId)}`,
        { method: 'DELETE' }
      ),

    setProjectPermissionScheme: (projectId: string, permissionSchemeId: string | null) =>
      request<ProjectPermissionSchemeBinding>(
        `/api/projects/${encodeURIComponent(projectId)}/permission-scheme`,
        {
          method: 'PUT',
          body: JSON.stringify({ permissionSchemeId })
        }
      ),

    listProjectPermissionOverrides: (projectId: string, principalId?: string | null) => {
      const query = principalId ? `?principalId=${encodeURIComponent(principalId)}` : ''
      return request<ProjectPermissionOverrideItem[]>(
        `/api/projects/${encodeURIComponent(projectId)}/permission-overrides${query}`
      )
    },

    replaceProjectUserOverrides: (
      projectId: string,
      principalId: string,
      items: ProjectPermissionOverrideInput[]
    ) =>
      request<ProjectPermissionOverrideItem[]>(
        `/api/projects/${encodeURIComponent(projectId)}/permission-overrides/${encodeURIComponent(principalId)}`,
        {
          method: 'PUT',
          body: JSON.stringify({ items })
        }
      ),

    deleteProjectPermissionOverride: (
      projectId: string,
      principalId: string,
      permissionKey: string
    ) =>
      request<void>(
        `/api/projects/${encodeURIComponent(projectId)}/permission-overrides/${encodeURIComponent(principalId)}/${encodeURIComponent(permissionKey)}`,
        { method: 'DELETE' }
      ),

    explainProjectPermissions: (projectId: string, principalId?: string | null) => {
      const query = principalId ? `?principalId=${encodeURIComponent(principalId)}` : ''
      return request<ProjectPermissionExplain>(
        `/api/projects/${encodeURIComponent(projectId)}/permissions/explain${query}`
      )
    },

    listAuthzAuditEvents: (
      workspaceId: string,
      params?: { projectId?: string | null; limit?: number | null }
    ) => {
      const sp = new URLSearchParams()
      if (params?.projectId) sp.set('projectId', params.projectId)
      if (typeof params?.limit === 'number' && Number.isFinite(params.limit)) {
        sp.set('limit', String(params.limit))
      }
      const qs = sp.toString()
      return request<AuthzAuditEventItem[]>(
        `/api/workspaces/${encodeURIComponent(workspaceId)}/authz-audit${qs ? `?${qs}` : ''}`
      )
    }
  }
}
