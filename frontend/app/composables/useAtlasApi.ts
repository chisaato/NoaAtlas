import type {
  AclRole,
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  ProjectAclItem,
  ProjectItem,
  ProjectVisibility,
  SavedViewItem,
  StarMapGraph,
  StateCategory,
  TaskDetail,
  TaskItem,
  TaskLinkType,
  TaskPriority,
  TaskResolution,
  ViewDisplayType,
  WorkflowItem
} from '~/types/atlas'

export interface JqlValidationResult {
  valid: boolean
  error?: string
  line?: number
  column?: number
  fields: string[]
}

// 携带 HTTP 状态码与解析后的响应体，便于调用方按状态码分支处理（如 JQL 校验的 400）
export class AtlasApiError extends Error {
  readonly status: number
  readonly body: unknown

  constructor(message: string, status: number, body: unknown) {
    super(message)
    this.name = 'AtlasApiError'
    this.status = status
    this.body = body
  }
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null
}

// 从错误响应体中提取可读信息：error / errors（ASP.NET ValidationProblemDetails）/ title / detail / message
export function extractApiErrorMessage(payload: unknown, fallback: string): string {
  if (!isRecord(payload)) {
    return fallback
  }

  if (typeof payload.error === 'string' && payload.error.trim()) {
    return payload.error.trim()
  }
  if (isRecord(payload.error) && typeof payload.error.message === 'string' && payload.error.message.trim()) {
    return payload.error.message.trim()
  }

  if (isRecord(payload.errors) && !Array.isArray(payload.errors)) {
    const parts: string[] = []
    for (const [field, value] of Object.entries(payload.errors)) {
      const messages = Array.isArray(value)
        ? value.filter((m): m is string => typeof m === 'string' && m.trim() !== '')
        : typeof value === 'string' && value.trim()
          ? [value.trim()]
          : []
      for (const message of messages) {
        parts.push(field ? `${field}: ${message}` : message)
      }
    }
    if (parts.length > 0) {
      return parts.join('；')
    }
  }

  for (const key of ['detail', 'title', 'message'] as const) {
    if (typeof payload[key] === 'string' && payload[key].trim()) {
      return payload[key].trim()
    }
  }

  return fallback
}

export function useAtlasApi() {
  const activePrincipalId = useState<string | null>('atlas-principal-id', () => null)

  async function request<T>(path: string, init?: RequestInit): Promise<T> {
    const headers = new Headers(init?.headers)
    if (!headers.has('Content-Type') && init?.body) {
      headers.set('Content-Type', 'application/json')
    }
    if (activePrincipalId.value) {
      headers.set('X-Principal-Id', activePrincipalId.value)
    }

    const res = await fetch(path, {
      ...init,
      headers
    })

    if (!res.ok) {
      const text = await res.text()
      let body: unknown = null
      let isJson = false
      if (text) {
        try {
          body = JSON.parse(text)
          isJson = true
        } catch {
          // 非 JSON 响应（网关/代理错误页等），按纯文本处理
        }
      }

      if (!isJson && text) {
        const snippet = text.trim().slice(0, 300)
        throw new AtlasApiError(snippet, res.status, null)
      }

      throw new AtlasApiError(
        extractApiErrorMessage(body, `请求失败 (${res.status})`),
        res.status,
        body
      )
    }

    if (res.status === 204) {
      return undefined as T
    }

    return (await res.json()) as T
  }

  return {
    activePrincipalId,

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

    listTasks: (params?: {
      jql?: string
      projectId?: string
      projectKey?: string
      includeSubtree?: boolean
      cycleId?: string
      category?: StateCategory
      readyOnly?: boolean
      includeImplicit?: boolean
      q?: string
    }) => {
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
      const query = qs.toString()
      return request<TaskItem[]>(`/api/tasks${query ? `?${query}` : ''}`)
    },

    getTask: (idOrKey: string) => request<TaskDetail>(`/api/tasks/${encodeURIComponent(idOrKey)}`),

    createTask: (payload: {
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
    }) =>
      request<TaskDetail>('/api/tasks', {
        method: 'POST',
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
      }
    ) =>
      request<TaskDetail>(`/api/tasks/${encodeURIComponent(idOrKey)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),

    deleteTask: (idOrKey: string) =>
      request<void>(`/api/tasks/${encodeURIComponent(idOrKey)}`, {
        method: 'DELETE'
      }),

    addComment: (idOrKey: string, contentMd: string) =>
      request<void>(`/api/tasks/${encodeURIComponent(idOrKey)}/activities`, {
        method: 'POST',
        body: JSON.stringify({ contentMd })
      }),

    addLink: (sourceIdOrKey: string, targetIdOrKey: string, linkType: TaskLinkType) =>
      request<void>(`/api/tasks/${encodeURIComponent(sourceIdOrKey)}/links`, {
        method: 'POST',
        body: JSON.stringify({ targetIdOrKey, linkType })
      }),

    removeLink: (sourceIdOrKey: string, targetIdOrKey: string, linkType: TaskLinkType) =>
      request<void>(
        `/api/tasks/${encodeURIComponent(sourceIdOrKey)}/links?targetIdOrKey=${encodeURIComponent(targetIdOrKey)}&linkType=${linkType}`,
        { method: 'DELETE' }
      ),

    getStarMap: (params?: { projectId?: string; cycleId?: string; rootTask?: string }) => {
      const qs = new URLSearchParams()
      if (params?.projectId) qs.set('projectId', params.projectId)
      if (params?.cycleId) qs.set('cycleId', params.cycleId)
      if (params?.rootTask) qs.set('rootTask', params.rootTask)
      const q = qs.toString()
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

    // 400 表示 JQL 语法错误：后端返回 { valid, error, line, column, fields }，结构化返回而非抛错
    validateJql: async (jql: string): Promise<JqlValidationResult> => {
      try {
        return await request<JqlValidationResult>('/api/jql/validate', {
          method: 'POST',
          body: JSON.stringify({ jql })
        })
      } catch (err) {
        if (err instanceof AtlasApiError && err.status === 400) {
          const body = isRecord(err.body) ? err.body : null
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
