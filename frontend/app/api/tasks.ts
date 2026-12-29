import type {
  StateCategory,
  TaskActivityPage,
  TaskDetail,
  TaskItem,
  TaskListPage,
  TaskPriority,
  TaskResolution,
  TaskServerSortBy,
  TaskServerSortDir,
  TaskSuggestItem
} from '../types/atlas'
import type { AtlasTransport } from './transport'

export const DEFAULT_LIST_PAGE_SIZE = 20 as const
export const LIST_PAGE_SIZE_OPTIONS = [20, 50, 100] as const
export type ListPageSize = (typeof LIST_PAGE_SIZE_OPTIONS)[number]

export function normalizeListPageSize(raw: unknown): ListPageSize {
  const num = Number(raw)
  if (num === 20 || num === 50 || num === 100) return num
  return DEFAULT_LIST_PAGE_SIZE
}

export function clampPageNumber(rawPage: number, totalPages: number): number {
  const maxPage = Math.max(1, Math.floor(totalPages || 1))
  if (!Number.isFinite(rawPage)) return 1
  return Math.min(maxPage, Math.max(1, Math.floor(rawPage)))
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
  page?: number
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
  // page 与 cursor 模式互斥：传 page 时不传 cursor
  if (params?.page !== undefined) {
    qs.set('page', String(params.page))
  } else if (params?.cursor) {
    qs.set('cursor', params.cursor)
  }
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

    suggestTasks: (params?: { q?: string; projectId?: string; limit?: number }) => {
      const qs = new URLSearchParams()
      if (params?.q !== undefined && params.q !== '') qs.set('q', params.q)
      if (params?.projectId) qs.set('projectId', params.projectId)
      if (params?.limit !== undefined) qs.set('limit', String(params.limit))
      const query = qs.toString()
      return request<TaskSuggestItem[]>(`/api/tasks/suggest${query ? `?${query}` : ''}`)
    },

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
