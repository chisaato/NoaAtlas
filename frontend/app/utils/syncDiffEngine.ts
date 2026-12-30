import type { TaskDetail } from '../types/atlas'
import type { ComposerDraftSummary, TaskDetailDraftSummary } from './localStorageInspector'
import {
  formatOutboxKindLabel,
  hasUnresolvedLocalReference,
  isLocalTaskId,
  sortOutboxFifo,
  type OutboxItem,
  type OutboxUpdateTaskPayload
} from './offlineOutbox'

export type SyncDiffStatus =
  | 'safe_push'
  | 'conflict'
  | 'remote_missing'
  | 'already_synced'
  | 'depends_on_local'
  | 'local_draft_only'
  | 'fetch_error'

export type SyncDiffEntryKind =
  | 'outbox_create'
  | 'outbox_update'
  | 'outbox_comment'
  | 'outbox_subtask'
  | 'detail_draft'
  | 'composer_draft'

export type SyncDiffDecision =
  | 'push'
  | 'use_server'
  | 'discard'
  | 'keep'
  | 'skip'
  | 'unresolved'

export interface SyncDiffFieldComparison {
  field: 'title' | 'descriptionMd' | 'state' | 'priority' | 'comment' | 'childTitle' | 'other'
  label: string
  localValue: string
  remoteValue: string
  changed: boolean
}

export interface SyncDiffItem {
  id: string
  rawId: string
  kind: SyncDiffEntryKind
  kindLabel: string
  status: SyncDiffStatus
  taskId: string | null
  taskKey: string | null
  title: string
  createdAt: number
  fields: SyncDiffFieldComparison[]
  allowedDecisions: SyncDiffDecision[]
  defaultDecision: SyncDiffDecision
  errorMessage?: string
  outboxItem?: OutboxItem
  detailDraft?: TaskDetailDraftSummary
  composerDraft?: ComposerDraftSummary
  serverTask?: TaskDetail
}

export interface ComputeSyncDiffInput {
  outbox: OutboxItem[]
  taskDrafts: TaskDetailDraftSummary[]
  composerDraft: ComposerDraftSummary | null
  fetchTask: (taskId: string) => Promise<TaskDetail>
  resolveTaskId?: (id: string) => string
  concurrency?: number
}

export const SYNC_DIFF_MAX_CONCURRENCY = 4

export async function mapWithConcurrency<T, R>(
  items: readonly T[],
  limit: number,
  fn: (item: T, index: number) => Promise<R>
): Promise<R[]> {
  if (items.length === 0) return []
  const effectiveLimit = Math.max(1, Math.min(SYNC_DIFF_MAX_CONCURRENCY, Math.floor(limit) || 1))
  const results = new Array<R>(items.length)
  let nextIndex = 0

  async function worker() {
    while (nextIndex < items.length) {
      const current = nextIndex
      nextIndex += 1
      results[current] = await fn(items[current]!, current)
    }
  }

  const workerCount = Math.min(effectiveLimit, items.length)
  await Promise.all(Array.from({ length: workerCount }, () => worker()))
  return results
}

export function isRemoteMissingError(err: unknown): boolean {
  if (!err || typeof err !== 'object') return false
  const maybe = err as { status?: number; statusCode?: number; code?: string; message?: string }
  const status = maybe.status ?? maybe.statusCode
  if (status === 404 || status === 403) return true
  if (maybe.code === 'not_found' || maybe.code === 'forbidden') return true
  if (typeof maybe.message === 'string' && /\b(404|403)\b/.test(maybe.message)) return true
  return false
}

function formatTextValue(val: string | null | undefined, emptyText = '（空）'): string {
  if (val === undefined || val === null) return emptyText
  const trimmed = val.trim()
  return trimmed.length > 0 ? val : emptyText
}

function getTargetTaskIdForOutbox(
  item: OutboxItem,
  resolveId: (id: string) => string
): string | null {
  switch (item.kind) {
    case 'createTask':
      return null
    case 'updateTask':
    case 'addComment':
      return resolveId(item.payload.taskId)
    case 'addSubtask':
      return resolveId(item.payload.parentTaskId)
  }
}

function isOutboxUpdateAlreadySynced(payload: OutboxUpdateTaskPayload, server: TaskDetail): boolean {
  let checkedAny = false

  if (payload.title !== undefined) {
    checkedAny = true
    if (payload.title !== server.title) return false
  }
  if (payload.descriptionMd !== undefined) {
    checkedAny = true
    if ((payload.descriptionMd ?? '') !== (server.descriptionMd ?? '')) return false
  }
  if (payload.priority !== undefined) {
    checkedAny = true
    if (payload.priority !== server.priority) return false
  }
  if (payload.stateId !== undefined) {
    checkedAny = true
    if (payload.stateId !== server.stateId) return false
  }
  if (payload.targetCategory !== undefined) {
    checkedAny = true
    if (payload.targetCategory !== server.stateCategory) return false
  }
  if (payload.resolution !== undefined) {
    checkedAny = true
    if (payload.resolution !== server.resolution) return false
  }
  if (payload.emoji !== undefined) {
    checkedAny = true
    if ((payload.emoji ?? null) !== (server.emoji ?? null)) return false
  }
  if (payload.assigneePrincipalId !== undefined) {
    checkedAny = true
    if ((payload.assigneePrincipalId ?? null) !== (server.assigneePrincipalId ?? null)) return false
  }
  if (payload.clearAssignee) {
    checkedAny = true
    if (server.assigneePrincipalId !== null) return false
  }
  if (payload.parentTaskId !== undefined) {
    checkedAny = true
    if ((payload.parentTaskId ?? null) !== (server.parentTaskId ?? null)) return false
  }
  if (payload.clearParent) {
    checkedAny = true
    if (server.parentTaskId !== null) return false
  }
  if (payload.labelIds !== undefined) {
    checkedAny = true
    const localIds = [...payload.labelIds].sort().join(',')
    const serverIds = (server.labels ?? []).map(l => l.id).sort().join(',')
    if (localIds !== serverIds) return false
  }
  if (payload.addLabelIds?.length || payload.removeLabelIds?.length || payload.moveToProjectId || payload.newShortKey) {
    return false
  }

  return checkedAny
}

function hasOutboxUpdateConflict(item: OutboxItem, server: TaskDetail): boolean {
  if (item.status === 'conflict') return true
  if (item.kind !== 'updateTask') return false
  const p = item.payload
  if (p.expectedUpdatedAt && server.updatedAt && p.expectedUpdatedAt !== server.updatedAt) {
    return true
  }
  if (p.baseTitle !== undefined && p.baseTitle !== server.title) {
    return true
  }
  if (p.baseDescriptionMd !== undefined && (p.baseDescriptionMd ?? '') !== (server.descriptionMd ?? '')) {
    return true
  }
  return false
}

function buildUpdateFields(
  payload: OutboxUpdateTaskPayload,
  server?: TaskDetail,
  conflict?: OutboxItem['conflict']
): SyncDiffFieldComparison[] {
  const fields: SyncDiffFieldComparison[] = []
  const remoteTitle = server?.title ?? conflict?.serverTitle
  const remoteDesc = server !== undefined ? server.descriptionMd : conflict?.serverDescriptionMd

  if (payload.title !== undefined) {
    fields.push({
      field: 'title',
      label: '标题',
      localValue: formatTextValue(payload.title),
      remoteValue: remoteTitle !== undefined ? formatTextValue(remoteTitle) : '（未获取到云端）',
      changed: remoteTitle === undefined || payload.title !== remoteTitle
    })
  }
  if (payload.descriptionMd !== undefined) {
    fields.push({
      field: 'descriptionMd',
      label: '正文',
      localValue: formatTextValue(payload.descriptionMd),
      remoteValue: remoteDesc !== undefined ? formatTextValue(remoteDesc) : '（未获取到云端）',
      changed: remoteDesc === undefined || (payload.descriptionMd ?? '') !== (remoteDesc ?? '')
    })
  }
  if (payload.stateId !== undefined || payload.targetCategory !== undefined || payload.resolution !== undefined) {
    const localState = [
      payload.targetCategory ?? payload.stateId,
      payload.resolution && payload.resolution !== 'None' ? `结论:${payload.resolution}` : ''
    ].filter(Boolean).join(' · ')
    const remoteState = server
      ? [server.stateName || server.stateCategory, server.resolution !== 'None' ? `结论:${server.resolution}` : '']
        .filter(Boolean).join(' · ')
      : '（未获取到云端）'
    fields.push({
      field: 'state',
      label: '状态',
      localValue: localState || '已修改',
      remoteValue: remoteState,
      changed: !server
        || (payload.stateId !== undefined && payload.stateId !== server.stateId)
        || (payload.targetCategory !== undefined && payload.targetCategory !== server.stateCategory)
        || (payload.resolution !== undefined && payload.resolution !== server.resolution)
    })
  }
  if (payload.priority !== undefined) {
    fields.push({
      field: 'priority',
      label: '优先级',
      localValue: payload.priority,
      remoteValue: server?.priority ?? '（未获取到云端）',
      changed: !server || payload.priority !== server.priority
    })
  }
  if (payload.summaryComment) {
    fields.push({
      field: 'comment',
      label: '摘要评论',
      localValue: formatTextValue(payload.summaryComment),
      remoteValue: '（新增条目）',
      changed: true
    })
  }
  return fields
}

function buildDetailDraftFields(draft: TaskDetailDraftSummary, server?: TaskDetail): SyncDiffFieldComparison[] {
  const fields: SyncDiffFieldComparison[] = []
  const dirty = new Set(draft.dirtyFields)

  if (dirty.has('title')) {
    const local = formatTextValue(draft.title)
    const remote = server ? formatTextValue(server.title) : '（未获取到云端）'
    fields.push({
      field: 'title',
      label: '标题草稿',
      localValue: local,
      remoteValue: remote,
      changed: !server || (draft.title ?? '') !== server.title
    })
  }
  if (dirty.has('description')) {
    const local = formatTextValue(draft.descriptionMd)
    const remote = server ? formatTextValue(server.descriptionMd) : '（未获取到云端）'
    fields.push({
      field: 'descriptionMd',
      label: '正文草稿',
      localValue: local,
      remoteValue: remote,
      changed: !server || (draft.descriptionMd ?? '') !== (server.descriptionMd ?? '')
    })
  }
  if (dirty.has('comment')) {
    fields.push({
      field: 'comment',
      label: '未发送评论',
      localValue: formatTextValue(draft.comment),
      remoteValue: '（尚未提交）',
      changed: true
    })
  }
  if (dirty.has('childTitle')) {
    fields.push({
      field: 'childTitle',
      label: '待建子任务',
      localValue: formatTextValue(draft.childTitle),
      remoteValue: '（尚未提交）',
      changed: true
    })
  }
  return fields
}

function isDetailDraftAlreadySynced(draft: TaskDetailDraftSummary, server: TaskDetail): boolean {
  const dirty = new Set(draft.dirtyFields)
  if (dirty.has('comment') || dirty.has('childTitle')) return false
  let checked = false
  if (dirty.has('title')) {
    checked = true
    if ((draft.title ?? '') !== server.title) return false
  }
  if (dirty.has('description')) {
    checked = true
    if ((draft.descriptionMd ?? '') !== (server.descriptionMd ?? '')) return false
  }
  return checked
}

function buildErrorMessage(err: unknown): string {
  if (err instanceof Error && err.message) return err.message
  if (err && typeof err === 'object' && 'message' in err && typeof (err as { message: unknown }).message === 'string') {
    return (err as { message: string }).message
  }
  return '拉取远端任务失败'
}

export async function computeSyncDiff(input: ComputeSyncDiffInput): Promise<SyncDiffItem[]> {
  const resolveId = input.resolveTaskId ?? ((id: string) => id)
  const sortedOutbox = sortOutboxFifo(input.outbox)
  const fetchIds = new Set<string>()

  for (const item of sortedOutbox) {
    if (item.kind === 'createTask') continue
    if (hasUnresolvedLocalReference(item, resolveId)) continue
    const targetId = getTargetTaskIdForOutbox(item, resolveId)
    if (targetId && !isLocalTaskId(targetId)) {
      fetchIds.add(targetId)
    }
  }

  for (const draft of input.taskDrafts) {
    const resolvedId = resolveId(draft.taskId)
    if (!isLocalTaskId(resolvedId)) {
      fetchIds.add(resolvedId)
    }
  }

  const serverMap = new Map<string, TaskDetail>()
  const errorMap = new Map<string, unknown>()
  const uniqueIds = Array.from(fetchIds)

  await mapWithConcurrency(
    uniqueIds,
    input.concurrency ?? SYNC_DIFF_MAX_CONCURRENCY,
    async (taskId) => {
      try {
        const detail = await input.fetchTask(taskId)
        serverMap.set(taskId, detail)
      } catch (err) {
        errorMap.set(taskId, err)
      }
    }
  )

  const result: SyncDiffItem[] = []

  for (const item of sortedOutbox) {
    if (item.kind === 'createTask') {
      result.push({
        id: `outbox:${item.id}`,
        rawId: item.id,
        kind: 'outbox_create',
        kindLabel: formatOutboxKindLabel(item.kind),
        status: 'safe_push',
        taskId: item.payload.tempId,
        taskKey: '待创建',
        title: item.payload.title || item.label,
        createdAt: item.createdAt,
        fields: [
          {
            field: 'title',
            label: '标题',
            localValue: formatTextValue(item.payload.title),
            remoteValue: '（云端尚不存在）',
            changed: true
          },
          ...(item.payload.descriptionMd !== undefined
            ? [{
                field: 'descriptionMd' as const,
                label: '正文',
                localValue: formatTextValue(item.payload.descriptionMd),
                remoteValue: '（云端尚不存在）',
                changed: true
              }]
            : [])
        ],
        allowedDecisions: ['push', 'discard', 'skip'],
        defaultDecision: 'push',
        outboxItem: item
      })
      continue
    }

    const targetId = getTargetTaskIdForOutbox(item, resolveId)
    if (!targetId || hasUnresolvedLocalReference(item, resolveId) || isLocalTaskId(targetId)) {
      result.push({
        id: `outbox:${item.id}`,
        rawId: item.id,
        kind: item.kind === 'updateTask'
          ? 'outbox_update'
          : (item.kind === 'addComment' ? 'outbox_comment' : 'outbox_subtask'),
        kindLabel: formatOutboxKindLabel(item.kind),
        status: 'depends_on_local',
        taskId: targetId,
        taskKey: targetId,
        title: item.label,
        createdAt: item.createdAt,
        fields: item.kind === 'updateTask' ? buildUpdateFields(item.payload) : [],
        allowedDecisions: item.kind === 'updateTask'
          ? ['skip', 'use_server']
          : ['skip', 'discard'],
        defaultDecision: 'skip',
        errorMessage: '依赖尚未同步的本地临时任务，需先同步前序创建项',
        outboxItem: item
      })
      continue
    }

    const fetchErr = errorMap.get(targetId)
    if (fetchErr !== undefined) {
      const missing = isRemoteMissingError(fetchErr)
      const status: SyncDiffStatus = missing ? 'remote_missing' : 'fetch_error'
      const isUpdate = item.kind === 'updateTask'
      result.push({
        id: `outbox:${item.id}`,
        rawId: item.id,
        kind: isUpdate
          ? 'outbox_update'
          : (item.kind === 'addComment' ? 'outbox_comment' : 'outbox_subtask'),
        kindLabel: formatOutboxKindLabel(item.kind),
        status,
        taskId: targetId,
        taskKey: targetId,
        title: item.label,
        createdAt: item.createdAt,
        fields: isUpdate ? buildUpdateFields(item.payload, undefined, item.conflict) : [],
        allowedDecisions: isUpdate
          ? (missing ? ['use_server', 'skip'] : ['skip', 'push', 'use_server'])
          : (missing ? ['discard', 'skip'] : ['skip', 'push', 'discard']),
        defaultDecision: missing ? (isUpdate ? 'use_server' : 'discard') : 'skip',
        errorMessage: missing ? '远端任务不存在或无访问权限（404/403）' : buildErrorMessage(fetchErr),
        outboxItem: item
      })
      continue
    }

    const serverTask = serverMap.get(targetId)!
    const taskKey = serverTask.displayKey || serverTask.shortKey || serverTask.id

    if (item.kind === 'updateTask') {
      const synced = isOutboxUpdateAlreadySynced(item.payload, serverTask)
      const conflict = !synced && hasOutboxUpdateConflict(item, serverTask)
      const status: SyncDiffStatus = synced
        ? 'already_synced'
        : (conflict ? 'conflict' : 'safe_push')
      const defaultDecision: SyncDiffDecision = synced
        ? 'use_server'
        : (conflict ? 'unresolved' : 'push')

      result.push({
        id: `outbox:${item.id}`,
        rawId: item.id,
        kind: 'outbox_update',
        kindLabel: formatOutboxKindLabel(item.kind),
        status,
        taskId: serverTask.id,
        taskKey,
        title: serverTask.title || item.label,
        createdAt: item.createdAt,
        fields: buildUpdateFields(item.payload, serverTask, item.conflict),
        allowedDecisions: ['push', 'use_server', 'skip'],
        defaultDecision,
        errorMessage: conflict ? (item.error || '云端任务在本地修改后已更新，请确认是否覆盖') : undefined,
        outboxItem: item,
        serverTask
      })
      continue
    }

    if (item.kind === 'addComment') {
      result.push({
        id: `outbox:${item.id}`,
        rawId: item.id,
        kind: 'outbox_comment',
        kindLabel: formatOutboxKindLabel(item.kind),
        status: 'safe_push',
        taskId: serverTask.id,
        taskKey,
        title: serverTask.title || item.label,
        createdAt: item.createdAt,
        fields: [
          {
            field: 'comment',
            label: '评论内容',
            localValue: formatTextValue(item.payload.contentMd),
            remoteValue: `已有 ${serverTask.activities.length} 条动态`,
            changed: true
          }
        ],
        allowedDecisions: ['push', 'discard', 'skip'],
        defaultDecision: 'push',
        outboxItem: item,
        serverTask
      })
      continue
    }

    result.push({
      id: `outbox:${item.id}`,
      rawId: item.id,
      kind: 'outbox_subtask',
      kindLabel: formatOutboxKindLabel(item.kind),
      status: 'safe_push',
      taskId: serverTask.id,
      taskKey,
      title: `${serverTask.title} → ${item.payload.title}`,
      createdAt: item.createdAt,
      fields: [
        {
          field: 'childTitle',
          label: '子任务标题',
          localValue: formatTextValue(item.payload.title),
          remoteValue: `当前 ${serverTask.childTotal} 个子任务`,
          changed: true
        }
      ],
      allowedDecisions: ['push', 'discard', 'skip'],
      defaultDecision: 'push',
      outboxItem: item,
      serverTask
    })
  }

  for (const draft of input.taskDrafts) {
    const resolvedId = resolveId(draft.taskId)
    if (isLocalTaskId(resolvedId)) {
      result.push({
        id: `draft:task:${draft.taskId}`,
        rawId: draft.taskId,
        kind: 'detail_draft',
        kindLabel: '详情草稿',
        status: 'depends_on_local',
        taskId: draft.taskId,
        taskKey: draft.taskId,
        title: draft.title || `任务草稿（${draft.taskId}）`,
        createdAt: draft.updatedAt,
        fields: buildDetailDraftFields(draft),
        allowedDecisions: ['keep', 'discard'],
        defaultDecision: 'keep',
        errorMessage: '关联本地临时任务，需待任务创建同步后再提交草稿',
        detailDraft: draft
      })
      continue
    }

    const fetchErr = errorMap.get(resolvedId)
    if (fetchErr !== undefined) {
      const missing = isRemoteMissingError(fetchErr)
      result.push({
        id: `draft:task:${draft.taskId}`,
        rawId: draft.taskId,
        kind: 'detail_draft',
        kindLabel: '详情草稿',
        status: missing ? 'remote_missing' : 'fetch_error',
        taskId: resolvedId,
        taskKey: resolvedId,
        title: draft.title || `任务草稿（${resolvedId}）`,
        createdAt: draft.updatedAt,
        fields: buildDetailDraftFields(draft),
        allowedDecisions: missing ? ['keep', 'discard'] : ['keep', 'push', 'discard'],
        defaultDecision: missing ? 'discard' : 'keep',
        errorMessage: missing ? '远端任务不存在或无访问权限（404/403）' : buildErrorMessage(fetchErr),
        detailDraft: draft
      })
      continue
    }

    const serverTask = serverMap.get(resolvedId)!
    const synced = isDetailDraftAlreadySynced(draft, serverTask)
    const status: SyncDiffStatus = synced ? 'already_synced' : 'safe_push'

    result.push({
      id: `draft:task:${draft.taskId}`,
      rawId: draft.taskId,
      kind: 'detail_draft',
      kindLabel: '详情草稿',
      status,
      taskId: serverTask.id,
      taskKey: serverTask.displayKey || serverTask.shortKey || serverTask.id,
      title: serverTask.title,
      createdAt: draft.updatedAt,
      fields: buildDetailDraftFields(draft, serverTask),
      allowedDecisions: ['keep', 'push', 'discard'],
      // 详情草稿绝不擅自提交：默认 keep（若已与云端完全一致则建议 discard）
      defaultDecision: synced ? 'discard' : 'keep',
      detailDraft: draft,
      serverTask
    })
  }

  if (input.composerDraft) {
    result.push({
      id: 'draft:composer',
      rawId: 'composerDraft',
      kind: 'composer_draft',
      kindLabel: '新建草稿',
      status: 'local_draft_only',
      taskId: null,
      taskKey: null,
      title: input.composerDraft.title || '未命名新建任务草稿',
      createdAt: input.composerDraft.updatedAt,
      fields: [
        {
          field: 'title',
          label: '草稿标题',
          localValue: formatTextValue(input.composerDraft.title),
          remoteValue: '（仅本地草稿）',
          changed: true
        },
        ...(input.composerDraft.descriptionPreview
          ? [{
              field: 'descriptionMd' as const,
              label: '正文预览',
              localValue: input.composerDraft.descriptionPreview,
              remoteValue: '（仅本地草稿）',
              changed: true
            }]
          : [])
      ],
      allowedDecisions: ['keep', 'discard'],
      defaultDecision: 'keep',
      composerDraft: input.composerDraft
    })
  }

  return result
}
