import type { StateCategory, TaskDetail, TaskPriority, TaskResolution } from '../types/atlas'

export type OutboxOperationKind = 'createTask' | 'updateTask' | 'addComment' | 'addSubtask'
export type OutboxItemStatus = 'pending' | 'syncing' | 'failed' | 'conflict'

export interface OutboxConflictSnapshot {
  serverUpdatedAt: string
  serverTitle: string
  serverDescriptionMd: string | null
  localTitle?: string
  localDescriptionMd?: string
  baseTitle?: string
  baseDescriptionMd?: string | null
  task?: TaskDetail
}

export interface OutboxCreateTaskPayload {
  tempId: string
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
}

export interface OutboxUpdateTaskPayload {
  taskId: string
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
  baseTitle?: string
  baseDescriptionMd?: string | null
}

export interface OutboxAddCommentPayload {
  taskId: string
  contentMd: string
}

export interface OutboxAddSubtaskPayload {
  tempId: string
  parentTaskId: string
  projectId: string
  title: string
}

export type OutboxPayload =
  | OutboxCreateTaskPayload
  | OutboxUpdateTaskPayload
  | OutboxAddCommentPayload
  | OutboxAddSubtaskPayload

interface OutboxItemBase {
  id: string
  status: OutboxItemStatus
  label: string
  idempotencyKey?: string
  error?: string
  conflict?: OutboxConflictSnapshot
  attempts: number
  createdAt: number
  updatedAt: number
}

export interface OutboxCreateTaskItem extends OutboxItemBase {
  kind: 'createTask'
  payload: OutboxCreateTaskPayload
}

export interface OutboxUpdateTaskItem extends OutboxItemBase {
  kind: 'updateTask'
  payload: OutboxUpdateTaskPayload
}

export interface OutboxAddCommentItem extends OutboxItemBase {
  kind: 'addComment'
  payload: OutboxAddCommentPayload
}

export interface OutboxAddSubtaskItem extends OutboxItemBase {
  kind: 'addSubtask'
  payload: OutboxAddSubtaskPayload
}

export type OutboxItem =
  | OutboxCreateTaskItem
  | OutboxUpdateTaskItem
  | OutboxAddCommentItem
  | OutboxAddSubtaskItem

export const LOCAL_TASK_ID_PREFIX = 'local-'

export function isLocalTaskId(idOrKey: string | null | undefined): boolean {
  return Boolean(idOrKey && idOrKey.startsWith(LOCAL_TASK_ID_PREFIX))
}

export function generateClientUuid(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID()
  }
  return `${Date.now().toString(16)}-${Math.random().toString(16).slice(2, 10)}-${Math.random().toString(16).slice(2, 10)}`
}

export function createLocalTaskId(): string {
  return `${LOCAL_TASK_ID_PREFIX}${generateClientUuid()}`
}

export function isTransientOfflineError(err: unknown): boolean {
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    return true
  }
  if (!(err instanceof Error)) {
    return false
  }
  if (err.name === 'AuthTransientError' || err.name === 'TypeError' || err.name === 'AbortError') {
    return true
  }
  return /failed to fetch|network|timeout|offline|load failed|abort|cancel/i.test(err.message)
}

export function extractContentConflict(err: unknown): OutboxConflictSnapshot | null {
  if (!err || typeof err !== 'object') return null
  const maybe = err as { status?: number; code?: string; body?: Record<string, unknown> }
  if (maybe.status !== 409) return null
  const body = maybe.body
  if (!body || (maybe.code !== 'task_content_conflict' && body.code !== 'task_content_conflict')) {
    return null
  }
  return {
    serverUpdatedAt: typeof body.serverUpdatedAt === 'string' ? body.serverUpdatedAt : new Date().toISOString(),
    serverTitle: typeof body.serverTitle === 'string' ? body.serverTitle : '',
    serverDescriptionMd: typeof body.serverDescriptionMd === 'string' ? body.serverDescriptionMd : null,
    task: body.task as TaskDetail | undefined
  }
}

/**
 * 离线创建的临时任务同步成功后，重写队列中后续引用该 tempId 的所有操作。
 */
export function rewriteOutboxReferences(
  items: OutboxItem[],
  tempId: string,
  realId: string
): OutboxItem[] {
  return items.map((item) => {
    if (item.kind === 'createTask') {
      if (item.payload.parentTaskId === tempId) {
        return { ...item, payload: { ...item.payload, parentTaskId: realId }, updatedAt: Date.now() }
      }
      return item
    }
    if (item.kind === 'updateTask') {
      const changedTask = item.payload.taskId === tempId
      const changedParent = item.payload.parentTaskId === tempId
      if (changedTask || changedParent) {
        return {
          ...item,
          payload: {
            ...item.payload,
            taskId: changedTask ? realId : item.payload.taskId,
            parentTaskId: changedParent ? realId : item.payload.parentTaskId
          },
          updatedAt: Date.now()
        }
      }
      return item
    }
    if (item.kind === 'addComment') {
      if (item.payload.taskId === tempId) {
        return { ...item, payload: { ...item.payload, taskId: realId }, updatedAt: Date.now() }
      }
      return item
    }
    if (item.kind === 'addSubtask') {
      if (item.payload.parentTaskId === tempId) {
        return { ...item, payload: { ...item.payload, parentTaskId: realId }, updatedAt: Date.now() }
      }
      return item
    }
    return item
  })
}

/**
 * 判断队列项是否仍引用尚未同步为真实 ID 的 local- 临时任务。
 */
export function hasUnresolvedLocalReference(
  item: OutboxItem,
  resolveId: (id: string) => string = id => id
): boolean {
  switch (item.kind) {
    case 'createTask':
      return Boolean(item.payload.parentTaskId && isLocalTaskId(resolveId(item.payload.parentTaskId)))
    case 'updateTask':
      return isLocalTaskId(resolveId(item.payload.taskId))
        || Boolean(item.payload.parentTaskId && isLocalTaskId(resolveId(item.payload.parentTaskId)))
    case 'addComment':
      return isLocalTaskId(resolveId(item.payload.taskId))
    case 'addSubtask':
      return isLocalTaskId(resolveId(item.payload.parentTaskId))
  }
}

export function sortOutboxFifo(items: OutboxItem[]): OutboxItem[] {
  return [...items].sort((a, b) => a.createdAt - b.createdAt)
}

export function formatOutboxKindLabel(kind: OutboxOperationKind): string {
  switch (kind) {
    case 'createTask': return '新建任务'
    case 'updateTask': return '更新任务'
    case 'addComment': return '发表评论'
    case 'addSubtask': return '新建子任务'
  }
}

export function applyForceOverwrite(item: OutboxItem): OutboxItem {
  if (item.kind !== 'updateTask') return item
  const { expectedUpdatedAt: _drop, ...rest } = item.payload
  return {
    ...item,
    status: 'pending',
    error: undefined,
    conflict: undefined,
    payload: rest,
    updatedAt: Date.now()
  }
}
