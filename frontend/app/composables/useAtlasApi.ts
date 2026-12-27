import { createAtlasAuthClient, AtlasApiError, extractApiErrorMessage } from '../utils/authClient'
import { purgeAllAtlasOfflineCache, syncAtlasCacheOwner } from './useAtlasCache'
import type {
  AclRole,
  ActiveSessionItem,
  AdminProviderPolicy,
  AdminSettingsResponse,
  AdminUserItem,
  ApiTokenItem,
  AttachmentItem,
  AuthSessionResponse,
  CliAuthApproveResponse,
  CliAuthRequestInfo,
  CompleteSetupRequest,
  CycleItem,
  ExternalIdentityItem,
  InviteCodeItem,
  OidcExchangeResult,
  PrincipalContext,
  PrincipalItem,
  ProjectAclItem,
  ProjectItem,
  ProjectVisibility,
  PublicAuthConfig,
  SavedViewItem,
  StarMapGraph,
  StateCategory,
  TaskActivityPage,
  TaskDetail,
  TaskItem,
  TaskLabelItem,
  TaskLinkDirection,
  TaskLinkSemantics,
  TaskLinkType,
  TaskLinkTypeItem,
  TaskLinkTypeTemplate,
  TaskListPage,
  TaskPriority,
  TaskResolution,
  TaskServerSortBy,
  TaskServerSortDir,
  ViewDisplayType,
  WorkflowItem,
  WorkspaceItem,
  WorkspaceMemberItem,
  WorkspaceRole
} from '~/types/atlas'

export interface JqlValidationResult {
  valid: boolean
  error?: string
  line?: number
  column?: number
  fields: string[]
}

export interface ListTasksParams {
  jql?: string
  projectId?: string
  projectKey?: string
  includeSubtree?: boolean
  cycleId?: string
  category?: StateCategory
  readyOnly?: boolean
  includeImplicit?: boolean
  q?: string
  limit?: number
  cursor?: string
  sortBy?: TaskServerSortBy
  sortDir?: TaskServerSortDir
  includeTotal?: boolean
}

export interface StarMapParams {
  projectId?: string
  cycleId?: string
  rootTask?: string
  includeClosed?: boolean
  maxNodes?: number
  maxDepth?: number
}

export function buildListTasksQuery(params?: ListTasksParams): string {
  const qs = new URLSearchParams()
  if (params?.jql) qs.set('jql', params.jql)
  if (params?.projectId) qs.set('projectId', params.projectId)
  if (params?.projectKey) qs.set('projectKey', params.projectKey)
  if (params?.includeSubtree !== undefined) qs.set('includeSubtree', String(params.includeSubtree))
  if (params?.cycleId) qs.set('cycleId', params.cycleId)
  if (params?.category) qs.set('category', params.category)
  if (params?.readyOnly) qs.set('readyOnly', 'true')
  if (params?.includeImplicit !== undefined) qs.set('includeImplicit', String(params.includeImplicit))
  if (params?.q) qs.set('q', params.q)
  if (params?.limit !== undefined) qs.set('limit', String(params.limit))
  if (params?.cursor) qs.set('cursor', params.cursor)
  if (params?.sortBy) qs.set('sortBy', params.sortBy)
  if (params?.sortDir) qs.set('sortDir', params.sortDir)
  if (params?.includeTotal !== undefined) qs.set('includeTotal', String(params.includeTotal))
  return qs.toString()
}

export function buildStarMapQuery(params?: StarMapParams): string {
  const qs = new URLSearchParams()
  if (params?.projectId) qs.set('projectId', params.projectId)
  if (params?.cycleId) qs.set('cycleId', params.cycleId)
  if (params?.rootTask) qs.set('rootTask', params.rootTask)
  if (params?.includeClosed !== undefined) qs.set('includeClosed', String(params.includeClosed))
  if (params?.maxNodes !== undefined) qs.set('maxNodes', String(params.maxNodes))
  if (params?.maxDepth !== undefined) qs.set('maxDepth', String(params.maxDepth))
  return qs.toString()
}

export function buildTaskActivitiesQuery(params?: { cursor?: string; limit?: number }): string {
  const qs = new URLSearchParams()
  if (params?.cursor) qs.set('cursor', params.cursor)
  if (params?.limit !== undefined) qs.set('limit', String(params.limit))
  return qs.toString()
}

const clientsByApp = new WeakMap<object, ReturnType<typeof createAtlasAuthClient>>()

export function useAtlasApi() {
  const nuxtApp = useNuxtApp()
  const config = useRuntimeConfig()
  const activePrincipalId = useState<string | null>('atlas-principal-id', () => null)
  const activeWorkspaceId = useState<string | null>('atlas-active-workspace-id', () => null)
  const authUser = useState<AuthSessionResponse['user'] | null>('atlas-auth-user', () => null)
  const authTransientMessage = useState<string | null>('atlas-auth-transient-msg', () => null)

  const existingClient = clientsByApp.get(nuxtApp)
  const client = existingClient ?? createAtlasAuthClient({
    apiBaseUrl: config.public.apiBaseUrl,
    devMockPrincipalId: () => activePrincipalId.value,
    getWorkspaceId: () => activeWorkspaceId.value,
    onSessionUpdated: (u) => {
      authUser.value = u
      authTransientMessage.value = null
      void syncAtlasCacheOwner(u?.principalId)
    },
    onSessionCleared: () => {
      authUser.value = null
      void purgeAllAtlasOfflineCache()
    }
  })
  if (!existingClient) {
    clientsByApp.set(nuxtApp, client)
  }

  async function request<T>(path: string, init?: RequestInit): Promise<T> {
    try {
      const result = await client.requestJson<T>(path, init)
      if (authTransientMessage.value) {
        authTransientMessage.value = null
      }
      return result
    } catch (err) {
      if (err instanceof Error && err.name === 'AuthTransientError') {
        authTransientMessage.value = err.message
      }
      throw err
    }
  }

  return {
    activePrincipalId,
    activeWorkspaceId,
    authUser,
    authTransientMessage,
    authClient: client,

    // --- 认证与会话 ---
    getAuthConfig: () => request<PublicAuthConfig>('/api/auth/config'),
    completeSetup: async (payload: CompleteSetupRequest) => {
      const session = await request<AuthSessionResponse>('/api/auth/setup', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      activeWorkspaceId.value = null
      if (typeof window !== 'undefined') {
        try {
          window.localStorage.removeItem('noa_atlas_workspace_id')
        } catch {
          // 忽略受限存储模式异常
        }
      }
      client.applySession(session)
      return session
    },
    login: async (payload: { login: string; password: string }) => {
      const session = await request<AuthSessionResponse>('/api/auth/login', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    register: async (payload: {
      username: string
      displayName?: string
      email?: string
      password: string
    }) => {
      const session = await request<AuthSessionResponse>('/api/auth/register', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    logout: async () => {
      const snap = client.snapshot()
      try {
        if (snap.refreshToken) {
          await client.authFetch('/api/auth/logout', {
            method: 'POST',
            body: JSON.stringify({ refreshToken: snap.refreshToken })
          })
        }
      } finally {
        client.clearSession()
      }
    },
    logoutAll: async () => {
      try {
        await request<void>('/api/auth/logout-all', { method: 'POST' })
      } finally {
        client.clearSession()
      }
    },
    listSessions: () => request<ActiveSessionItem[]>('/api/auth/sessions'),
    revokeSession: (familyId: string) =>
      request<void>(`/api/auth/sessions/${encodeURIComponent(familyId)}`, { method: 'DELETE' }),
    changePassword: (payload: { currentPassword?: string; newPassword: string }) =>
      request<{ hasPassword: boolean }>('/api/auth/password', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),

    // --- OIDC 与外部身份 ---
    buildOidcLoginUrl: (providerKey: string, returnUrl: string) =>
      client.resolveUrl(`/api/auth/oidc/${encodeURIComponent(providerKey)}/login?returnUrl=${encodeURIComponent(returnUrl)}`),
    startOidcLink: (providerKey: string, returnUrl: string) =>
      request<{ authorizeUrl: string }>(`/api/auth/oidc/${encodeURIComponent(providerKey)}/link/start`, {
        method: 'POST',
        body: JSON.stringify({ returnUrl })
      }),
    exchangeOidcCode: async (code: string) => {
      const res = await request<OidcExchangeResult>('/api/auth/oidc/exchange', {
        method: 'POST',
        body: JSON.stringify({ code })
      })
      if (res.outcome === 'session') {
        client.applySession({
          accessToken: res.accessToken,
          accessExpiresAt: res.accessExpiresAt,
          refreshToken: res.refreshToken,
          refreshExpiresAt: res.refreshExpiresAt,
          user: res.user
        })
      }
      return res
    },
    linkExistingOidc: async (payload: { ticket: string; login: string; password: string }) => {
      const session = await request<AuthSessionResponse>('/api/auth/oidc/link-existing', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    createUserFromOidc: async (payload: {
      ticket: string
      username: string
      displayName?: string
      email?: string
      inviteCode?: string
    }) => {
      const session = await request<AuthSessionResponse>('/api/auth/oidc/create-user', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    listIdentities: () => request<{ hasPassword: boolean; identities: ExternalIdentityItem[] }>('/api/auth/identities'),
    unlinkIdentity: (id: string) =>
      request<void>(`/api/auth/identities/${encodeURIComponent(id)}`, { method: 'DELETE' }),

    // --- 个人访问令牌 PAT ---
    listTokens: () => request<ApiTokenItem[]>('/api/tokens'),
    createToken: (payload: { name: string; principalId?: string; expiresInDays?: number }) =>
      request<{ id: string; name: string; tokenPrefix: string; plainTextToken: string; expiresAt?: string | null }>('/api/tokens', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    revokeToken: (id: string) =>
      request<void>(`/api/tokens/${encodeURIComponent(id)}`, { method: 'DELETE' }),

    // --- 超管后台 ---
    getAdminSettings: () => request<AdminSettingsResponse>('/api/admin/settings'),
    updateAdminSettings: (payload: {
      allowLocalRegistration?: boolean
      allowOidcCreateUser?: boolean
      defaultRole?: string
      workspaceOnboardingMode?: WorkspaceOnboardingMode
      defaultSharedWorkspaceId?: string | null
      providerPolicies?: Record<string, AdminProviderPolicy>
    }) =>
      request<AdminSettingsResponse>('/api/admin/settings', {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    listAdminUsers: () => request<AdminUserItem[]>('/api/admin/users'),
    createAdminUser: (payload: {
      username: string
      displayName?: string
      email?: string
      password?: string
      isInstanceAdmin?: boolean
    }) =>
      request<AdminUserItem>('/api/admin/users', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    updateAdminUser: (
      principalId: string,
      payload: { isInstanceAdmin?: boolean; isDisabled?: boolean; displayName?: string }
    ) =>
      request<AdminUserItem>(`/api/admin/users/${encodeURIComponent(principalId)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    listInvites: () => request<InviteCodeItem[]>('/api/admin/invites'),
    createInvite: (payload: { note?: string; maxUses?: number; expiresInDays?: number }) =>
      request<{
        id: string
        codePrefix: string
        plainTextCode: string
        note?: string | null
        maxUses: number
        expiresAt?: string | null
      }>('/api/admin/invites', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    revokeInvite: (id: string) =>
      request<void>(`/api/admin/invites/${encodeURIComponent(id)}`, { method: 'DELETE' }),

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

    // --- 核心业务 ---
    getMe: () => request<PrincipalContext>('/api/me'),
    listPrincipals: () => request<PrincipalItem[]>('/api/principals'),
    listWorkflows: () => request<WorkflowItem[]>('/api/workflows'),

    listProjects: () => request<ProjectItem[]>('/api/projects'),
    createProject: (payload: {
      name: string
      keyPrefix?: string | null
      description?: string | null
      parentId?: string | null
      workflowId?: string | null
      isImplicit?: boolean
      visibility?: ProjectVisibility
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
      }
    ) =>
      request<ProjectItem>(`/api/projects/${id}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    listProjectAcl: (projectId: string) => request<ProjectAclItem[]>(`/api/projects/${projectId}/acl`),
    upsertProjectAcl: (projectId: string, payload: { principalId: string; role: AclRole }) =>
      request<void>(`/api/projects/${projectId}/acl`, {
        method: 'PUT',
        body: JSON.stringify(payload)
      }),
    deleteProjectAcl: (projectId: string, principalId: string) =>
      request<void>(`/api/projects/${projectId}/acl/${principalId}`, {
        method: 'DELETE'
      }),

    listTasksPage: (params?: ListTasksParams) => {
      const query = buildListTasksQuery(params)
      return request<TaskListPage>(`/api/tasks${query ? `?${query}` : ''}`)
    },

    listTasks: async (params?: ListTasksParams): Promise<TaskItem[]> => {
      const query = buildListTasksQuery(params)
      const page = await request<TaskListPage>(`/api/tasks${query ? `?${query}` : ''}`)
      return page.items
    },

    getTask: (idOrKey: string) => request<TaskDetail>(`/api/tasks/${encodeURIComponent(idOrKey)}`),

    listTaskActivities: (idOrKey: string, params?: { cursor?: string; limit?: number }) => {
      const query = buildTaskActivitiesQuery(params)
      return request<TaskActivityPage>(
        `/api/tasks/${encodeURIComponent(idOrKey)}/activities${query ? `?${query}` : ''}`
      )
    },

    createTask: (
      payload: {
        projectId?: string
        projectKey?: string
        title: string
        descriptionMd?: string
        emoji?: string
        stateId?: string
        initialCategory?: StateCategory
        priority?: TaskPriority
        parentTaskId?: string
        assigneePrincipalId?: string
        cycleId?: string
        labelIds?: string[]
      },
      opts?: { idempotencyKey?: string }
    ) =>
      request<TaskDetail>('/api/tasks', {
        method: 'POST',
        headers: opts?.idempotencyKey ? { 'Idempotency-Key': opts.idempotencyKey } : undefined,
        body: JSON.stringify(payload)
      }),

    updateTask: (
      idOrKey: string,
      payload: {
        title?: string
        descriptionMd?: string
        emoji?: string
        stateId?: string
        targetCategory?: StateCategory
        resolution?: TaskResolution
        priority?: TaskPriority
        sortOrder?: number
        assigneePrincipalId?: string
        clearAssignee?: boolean
        parentTaskId?: string
        clearParent?: boolean
        moveToProjectId?: string
        newShortKey?: string
        summaryComment?: string
        expectedUpdatedAt?: string
        labelIds?: string[]
        addLabelIds?: string[]
        removeLabelIds?: string[]
      }
    ) =>
      request<TaskDetail>(`/api/tasks/${encodeURIComponent(idOrKey)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),

    // --- 标签与互斥标签组 ---
    listLabels: (projectId?: string) => {
      const qs = new URLSearchParams()
      if (projectId) qs.set('projectId', projectId)
      const query = qs.toString()
      return request<TaskLabelItem[]>(`/api/labels${query ? `?${query}` : ''}`)
    },
    createLabel: (payload: {
      projectId?: string | null
      name: string
      color?: string | null
      description?: string | null
      groupKey?: string | null
      groupName?: string | null
      sortOrder?: number
    }) =>
      request<TaskLabelItem>('/api/labels', {
        method: 'POST',
        body: JSON.stringify({
          projectId: payload.projectId ?? null,
          name: payload.name,
          color: payload.color ?? '#64748b',
          description: payload.description ?? null,
          groupKey: payload.groupKey ?? null,
          groupName: payload.groupName ?? null,
          sortOrder: payload.sortOrder ?? 50
        })
      }),
    updateLabel: (
      id: string,
      payload: {
        name?: string | null
        color?: string | null
        description?: string | null
        clearDescription?: boolean
        groupKey?: string | null
        groupName?: string | null
        clearGroup?: boolean
        sortOrder?: number
      }
    ) =>
      request<TaskLabelItem>(`/api/labels/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify({
          ...payload,
          clearDescription: payload.clearDescription ?? false,
          clearGroup: payload.clearGroup ?? false
        })
      }),
    deleteLabel: (id: string) =>
      request<void>(`/api/labels/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),

    deleteTask: (idOrKey: string) =>
      request<void>(`/api/tasks/${encodeURIComponent(idOrKey)}`, {
        method: 'DELETE'
      }),

    addComment: (idOrKey: string, contentMd: string, opts?: { idempotencyKey?: string }) =>
      request<void>(`/api/tasks/${encodeURIComponent(idOrKey)}/activities`, {
        method: 'POST',
        headers: opts?.idempotencyKey ? { 'Idempotency-Key': opts.idempotencyKey } : undefined,
        body: JSON.stringify({ contentMd })
      }),

    listLinkTypes: (includeDisabled = false) =>
      request<TaskLinkTypeItem[]>(`/api/link-types${includeDisabled ? '?includeDisabled=true' : ''}`),

    listAdminLinkTypeTemplates: () =>
      request<TaskLinkTypeTemplate[]>('/api/admin/link-types/templates'),

    applyAdminLinkTypeTemplate: (payload: { templateKey: string; disableOthers?: boolean }) =>
      request<TaskLinkTypeItem[]>('/api/admin/link-types/apply-template', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),

    createAdminLinkType: (payload: {
      key: string
      name: string
      outwardLabel: string
      inwardLabel: string
      semantics: TaskLinkSemantics
      enforceAcyclic?: boolean
      color?: string
      sortOrder?: number
      isEnabled?: boolean
    }) =>
      request<TaskLinkTypeItem>('/api/admin/link-types', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),

    updateAdminLinkType: (
      id: string,
      payload: {
        name?: string
        outwardLabel?: string
        inwardLabel?: string
        semantics?: TaskLinkSemantics
        enforceAcyclic?: boolean
        color?: string
        sortOrder?: number
        isEnabled?: boolean
      }
    ) =>
      request<TaskLinkTypeItem>(`/api/admin/link-types/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),

    deleteAdminLinkType: (id: string) =>
      request<void>(`/api/admin/link-types/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),

    addLink: (
      sourceIdOrKey: string,
      targetIdOrKey: string,
      options:
        | TaskLinkType
        | { linkTypeKey?: string; linkType?: TaskLinkType; direction?: TaskLinkDirection }
    ) => {
      const body = typeof options === 'string'
        ? { targetIdOrKey, linkType: options }
        : {
            targetIdOrKey,
            linkTypeKey: options.linkTypeKey,
            linkType: options.linkType,
            direction: options.direction ?? 'Outward'
          }
      return request<void>(`/api/tasks/${encodeURIComponent(sourceIdOrKey)}/links`, {
        method: 'POST',
        body: JSON.stringify(body)
      })
    },

    removeLink: (
      sourceIdOrKey: string,
      targetIdOrKey: string,
      options:
        | TaskLinkType
        | { linkTypeKey?: string; linkType?: TaskLinkType; direction?: TaskLinkDirection }
    ) => {
      const qs = new URLSearchParams({ targetIdOrKey })
      if (typeof options === 'string') {
        qs.set('linkType', options)
      } else {
        if (options.linkTypeKey) qs.set('linkTypeKey', options.linkTypeKey)
        if (options.linkType) qs.set('linkType', options.linkType)
        if (options.direction) qs.set('direction', options.direction)
      }
      return request<void>(
        `/api/tasks/${encodeURIComponent(sourceIdOrKey)}/links?${qs.toString()}`,
        { method: 'DELETE' }
      )
    },

    getStarMap: (params?: StarMapParams) => {
      const q = buildStarMapQuery(params)
      return request<StarMapGraph>(`/api/starmap${q ? `?${q}` : ''}`)
    },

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

    // --- 附件与图片对象存储 ---
    uploadAttachment: (file: File, opts?: { projectId?: string; taskId?: string }) => {
      const form = new FormData()
      form.append('file', file)
      if (opts?.projectId) form.append('projectId', opts.projectId)
      if (opts?.taskId) form.append('taskId', opts.taskId)
      // 严禁手写 Content-Type，交由浏览器自动生成 multipart boundary
      return request<AttachmentItem>('/api/attachments', {
        method: 'POST',
        body: form
      })
    },
    listAttachments: (params?: { projectId?: string; taskId?: string }) => {
      const qs = new URLSearchParams()
      if (params?.projectId) qs.set('projectId', params.projectId)
      if (params?.taskId) qs.set('taskId', params.taskId)
      const query = qs.toString()
      return request<AttachmentItem[]>(`/api/attachments${query ? `?${query}` : ''}`)
    },
    deleteAttachment: (id: string) =>
      request<void>(`/api/attachments/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),
    fetchAttachmentBlobUrl: async (url: string): Promise<string> => {
      const res = await client.authFetch(url)
      if (!res.ok) {
        throw new AtlasApiError(`附件加载失败 (${res.status})`, res.status, null)
      }
      const blob = await res.blob()
      return URL.createObjectURL(blob)
    },

    // --- CLI 浏览器 PKCE 授权 ---
    getCliAuthRequest: (requestId: string) =>
      request<CliAuthRequestInfo>(`/api/auth/cli/authorize/${encodeURIComponent(requestId)}`),
    approveCliAuthRequest: (requestId: string, coAuthorName?: string | null) =>
      request<CliAuthApproveResponse>(`/api/auth/cli/authorize/${encodeURIComponent(requestId)}/approve`, {
        method: 'POST',
        body: JSON.stringify({ coAuthorName: coAuthorName?.trim() || null })
      }),
    denyCliAuthRequest: (requestId: string) =>
      request<void>(`/api/auth/cli/authorize/${encodeURIComponent(requestId)}/deny`, {
        method: 'POST'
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
