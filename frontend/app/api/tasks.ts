import type {
  StateCategory,
  TaskActivityPage,
  TaskDetail,
  TaskItem,
  TaskListPage,
  TaskPriority,
  TaskResolution,
  TaskServerSortBy,
  TaskServerSortDir
} from '../types/atlas'
import type { AtlasTransport } from './transport'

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

export function buildTaskActivitiesQuery(params?: { cursor?: string; limit?: number }): string {
  const qs = new URLSearchParams()
  if (params?.cursor) qs.set('cursor', params.cursor)
  if (params?.limit !== undefined) qs.set('limit', String(params.limit))
  return qs.toString()
}

export function createTasksApi(transport: AtlasTransport) {
  const { request } = transport

  return {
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

    deleteTask: (idOrKey: string) =>
      request<void>(`/api/tasks/${encodeURIComponent(idOrKey)}`, {
        method: 'DELETE'
      }),

    addComment: (idOrKey: string, contentMd: string, opts?: { idempotencyKey?: string }) =>
      request<void>(`/api/tasks/${encodeURIComponent(idOrKey)}/activities`, {
        method: 'POST',
        headers: opts?.idempotencyKey ? { 'Idempotency-Key': opts.idempotencyKey } : undefined,
        body: JSON.stringify({ contentMd })
      })
  }
}
