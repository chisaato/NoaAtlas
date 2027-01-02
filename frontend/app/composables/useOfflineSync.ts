import {
  deleteOfflineRecord,
  listOfflineRecordsByNamespace,
  writeOfflineRecord
} from '../utils/offlineDb'
import {
  applyForceOverwrite,
  createLocalTaskId,
  extractContentConflict,
  generateClientUuid,
  hasUnresolvedLocalReference,
  isLocalTaskId,
  isTransientOfflineError,
  rewriteOutboxReferences,
  sortOutboxFifo,
  type OutboxConflictSnapshot,
  type OutboxCreateTaskPayload,
  type OutboxItem,
  type OutboxUpdateTaskPayload
} from '../utils/offlineOutbox'
import { getWorkspaceTaskPath } from '../utils/workspaceRoutes'
import { getTaskRouteKey, type ProjectItem, type TaskDetail } from '../types/atlas'
import { toTaskEntity } from './useAtlasCache'

const tempIdToRealTask = new Map<string, { id: string; routeKey: string }>()
let syncListenersBound = false
let syncInFlight: Promise<void> | null = null

export function resolvePendingTaskId(idOrKey: string): string {
  return tempIdToRealTask.get(idOrKey)?.id ?? idOrKey
}

export function useOfflineSync() {
  const api = useAtlasApi()
  const cache = useAtlasCache()
  const router = useRouter()
  const route = useRoute()
  const toast = useToast()

  const items = useState<OutboxItem[]>('atlas-outbox-items', () => [])
  const drawerOpen = useState<boolean>('atlas-outbox-drawer-open', () => false)
  const syncing = useState<boolean>('atlas-outbox-syncing', () => false)
  const hydratedNsKey = useState<string>('atlas-outbox-hydrated-ns', () => '')
  const lastServerAppliedTask = useState<{ task: TaskDetail; seq: number } | null>('atlas-sync-server-applied', () => null)

  const pendingCount = computed(() => items.value.filter(i => i.status === 'pending' || i.status === 'syncing').length)
  const failedCount = computed(() => items.value.filter(i => i.status === 'failed').length)
  const conflictCount = computed(() => items.value.filter(i => i.status === 'conflict').length)
  const totalAttentionCount = computed(() => pendingCount.value + failedCount.value + conflictCount.value)

  function hasPendingForTask(taskId: string): boolean {
    if (isLocalTaskId(taskId)) return true
    return items.value.some((item) => {
      if (item.kind === 'createTask' && (item.payload as OutboxCreateTaskPayload).tempId === taskId) return true
      if (item.kind === 'updateTask' && (item.payload as OutboxUpdateTaskPayload).taskId === taskId) return true
      if (item.kind === 'addComment' && (item.payload as OutboxAddCommentPayload).taskId === taskId) return true
      if (item.kind === 'addSubtask' && (item.payload as OutboxAddSubtaskPayload).parentTaskId === taskId) return true
      return false
    })
  }

  async function persistItem(item: OutboxItem) {
    const ns = cache.resolveNamespace()
    if (!ns) return
    await writeOfflineRecord('outbox', ns.userId, ns.workspaceId, item.id, item, item.updatedAt)
  }

  async function removePersistedItem(id: string) {
    const ns = cache.resolveNamespace()
    if (!ns) return
    await deleteOfflineRecord('outbox', ns.userId, ns.workspaceId, id)
  }

  async function hydrateOutbox(force = false) {
    const ns = cache.resolveNamespace()
    if (!ns) return
    const key = `${ns.userId}:${ns.workspaceId}`
    if (!force && hydratedNsKey.value === key) return
    hydratedNsKey.value = key
    const records = await listOfflineRecordsByNamespace<OutboxItem>('outbox', ns.userId, ns.workspaceId)
    items.value = sortOutboxFifo(records.map(r => r.value))
  }

  function buildOptimisticTask(payload: OutboxCreateTaskPayload, project: ProjectItem | undefined): TaskDetail {
    const now = new Date().toISOString()
    const defaultState = project?.effectiveWorkflow.states.find(s => s.category === (payload.initialCategory ?? 'Open'))
      ?? project?.effectiveWorkflow.states[0]
    const me = api.authUser.value
    return {
      id: payload.tempId,
      workspaceId: project?.workspaceId ?? api.activeWorkspaceId.value ?? '',
      number: 0,
      displayKey: '待同步',
      projectId: payload.projectId ?? project?.id ?? '',
      projectName: project?.name ?? '待同步项目',
      projectPrefix: project?.keyPrefix ?? null,
      isImplicitProject: Boolean(project?.isImplicit),
      namespaceProjectId: project?.id ?? '',
      seqNum: 0,
      shortKey: null,
      aliases: [],
      parentTaskId: payload.parentTaskId ?? null,
      parentKey: null,
      parentTitle: null,
      stateId: payload.stateId ?? defaultState?.id ?? '',
      stateName: defaultState?.name ?? '待办',
      stateCategory: defaultState?.category ?? payload.initialCategory ?? 'Open',
      stateColor: defaultState?.color ?? '#64748b',
      resolution: 'None',
      title: payload.title,
      descriptionMd: payload.descriptionMd ?? null,
      emoji: payload.emoji ?? null,
      priority: payload.priority ?? 'Medium',
      sortOrder: 0,
      assigneePrincipalId: payload.assigneePrincipalId ?? null,
      assigneeName: null,
      assigneeKind: null,
      creatorPrincipalId: me?.principalId ?? '',
      childTotal: 0,
      childDone: 0,
      unresolvedBlockerCount: 0,
      isReady: true,
      cycleIds: payload.cycleId ? [payload.cycleId] : [],
      mountedProjectIds: [],
      labels: [],
      children: [],
      links: [],
      activities: [],
      activitiesHasMore: false,
      activitiesNextCursor: null,
      createdAt: now,
      updatedAt: now,
      closedAt: null
    }
  }

  async function enqueueCreateTask(
    payload: Omit<OutboxCreateTaskPayload, 'tempId'>,
    project?: ProjectItem,
    idempotencyKey = generateClientUuid()
  ): Promise<TaskDetail> {
    await hydrateOutbox()
    const tempId = createLocalTaskId()
    const fullPayload: OutboxCreateTaskPayload = { ...payload, tempId }
    const now = Date.now()
    const item: OutboxItem = {
      id: generateClientUuid(),
      kind: 'createTask',
      status: 'pending',
      label: payload.title,
      idempotencyKey,
      payload: fullPayload,
      attempts: 0,
      createdAt: now,
      updatedAt: now
    }
    items.value = sortOutboxFifo([...items.value, item])
    await persistItem(item)

    const optimistic = buildOptimisticTask(fullPayload, project)
    await cache.writeCachedTaskDetail(optimistic)
    if (optimistic.projectId) {
      await cache.prependTaskToCachedLists(optimistic.projectId, toTaskEntity(optimistic))
    }
    return optimistic
  }

  async function enqueueUpdateTask(payload: OutboxUpdateTaskPayload, label: string) {
    await hydrateOutbox()
    const now = Date.now()
    const item: OutboxItem = {
      id: generateClientUuid(),
      kind: 'updateTask',
      status: 'pending',
      label,
      payload,
      attempts: 0,
      createdAt: now,
      updatedAt: now
    }
    items.value = sortOutboxFifo([...items.value, item])
    await persistItem(item)

    // 乐观更新本地缓存实体与详情
    const existingDetail = await cache.readCachedTaskDetail(payload.taskId)
    if (existingDetail) {
      const patched: TaskDetail = {
        ...existingDetail,
        title: payload.title ?? existingDetail.title,
        descriptionMd: payload.descriptionMd !== undefined ? payload.descriptionMd : existingDetail.descriptionMd,
        priority: payload.priority ?? existingDetail.priority,
        stateId: payload.stateId ?? existingDetail.stateId,
        resolution: payload.resolution ?? existingDetail.resolution,
        stateCategory: payload.targetCategory ?? existingDetail.stateCategory,
        updatedAt: new Date(now).toISOString()
      }
      await cache.writeCachedTaskDetail(patched)
      await cache.replaceTaskInCachedLists(toTaskEntity(patched))
    }
  }

  async function enqueueContentConflict(
    payload: OutboxUpdateTaskPayload,
    label: string,
    conflict: OutboxConflictSnapshot
  ) {
    await hydrateOutbox()
    const now = Date.now()
    const item: OutboxItem = {
      id: generateClientUuid(),
      kind: 'updateTask',
      status: 'conflict',
      label,
      payload,
      error: '标题或正文与云端最新内容冲突',
      conflict: {
        ...conflict,
        localTitle: payload.title,
        localDescriptionMd: payload.descriptionMd,
        baseTitle: payload.baseTitle,
        baseDescriptionMd: payload.baseDescriptionMd
      },
      attempts: 1,
      createdAt: now,
      updatedAt: now
    }
    items.value = sortOutboxFifo([...items.value, item])
    await persistItem(item)
    drawerOpen.value = true
    return item
  }

  async function enqueueAddComment(taskId: string, contentMd: string, taskLabel: string, idempotencyKey = generateClientUuid()) {
    await hydrateOutbox()
    const now = Date.now()
    const item: OutboxItem = {
      id: generateClientUuid(),
      kind: 'addComment',
      status: 'pending',
      label: `${taskLabel}：${contentMd.slice(0, 24)}`,
      idempotencyKey,
      payload: { taskId, contentMd },
      attempts: 0,
      createdAt: now,
      updatedAt: now
    }
    items.value = sortOutboxFifo([...items.value, item])
    await persistItem(item)

    const me = api.authUser.value
    const optimisticActivity: TaskDetail['activities'][number] = {
      id: `local-comment-${item.id}`,
      actorPrincipalId: me?.principalId ?? '',
      actorName: me?.displayName ?? '我',
      actorKind: me?.kind ?? 'Human',
      action: 'COMMENTED',
      field: null,
      oldValue: null,
      newValue: null,
      detailMd: contentMd,
      isAgentSummary: false,
      createdAt: new Date(now).toISOString()
    }

    const existingDetail = await cache.readCachedTaskDetail(taskId)
    if (existingDetail) {
      await cache.writeCachedTaskDetail({
        ...existingDetail,
        activities: [optimisticActivity, ...existingDetail.activities]
      })
    }
    return optimisticActivity
  }

  async function enqueueAddSubtask(
    parentTaskId: string,
    projectId: string,
    title: string,
    idempotencyKey = generateClientUuid()
  ) {
    await hydrateOutbox()
    const tempId = createLocalTaskId()
    const now = Date.now()
    const item: OutboxItem = {
      id: generateClientUuid(),
      kind: 'addSubtask',
      status: 'pending',
      label: `子任务：${title}`,
      idempotencyKey,
      payload: { tempId, parentTaskId, projectId, title },
      attempts: 0,
      createdAt: now,
      updatedAt: now
    }
    items.value = sortOutboxFifo([...items.value, item])
    await persistItem(item)

    const optimisticSubtask: TaskDetail['children'][number] = {
      id: tempId,
      number: 0,
      shortKey: null,
      displayKey: '待同步',
      title,
      stateName: '待办',
      stateCategory: 'Open',
      stateColor: '#64748b',
      priority: 'Medium'
    }

    const parent = await cache.readCachedTaskDetail(parentTaskId)
    if (parent) {
      await cache.writeCachedTaskDetail({
        ...parent,
        childTotal: parent.childTotal + 1,
        children: [...parent.children, optimisticSubtask]
      })
    }
    return optimisticSubtask
  }

  async function applyTempIdRewrite(tempId: string, created: TaskDetail) {
    const realRouteKey = getTaskRouteKey(created)
    tempIdToRealTask.set(tempId, { id: created.id, routeKey: realRouteKey })
    items.value = rewriteOutboxReferences(items.value, tempId, created.id)
    for (const updated of items.value) {
      await persistItem(updated)
    }
    await cache.removeCachedTask(tempId)
    await cache.writeCachedTaskDetail(created)
    await cache.prependTaskToCachedLists(created.projectId, toTaskEntity(created))

    const encodedTemp = encodeURIComponent(tempId)
    if (
      route.path === `/tasks/${tempId}`
      || route.path === `/tasks/${encodedTemp}`
      || route.path.endsWith(`/tasks/${tempId}`)
      || route.path.endsWith(`/tasks/${encodedTemp}`)
    ) {
      const wsId = created.workspaceId
      const targetPath = wsId
        ? getWorkspaceTaskPath(wsId, realRouteKey)
        : `/tasks/${encodeURIComponent(realRouteKey)}`
      await router.replace(targetPath)
    }
  }

  async function executeSingleItem(item: OutboxItem): Promise<'done' | 'retry' | 'conflict' | 'failed'> {
    const current = items.value.find(i => i.id === item.id)
    if (!current) return 'done'
    current.status = 'syncing'
    current.attempts += 1
    current.updatedAt = Date.now()
    await persistItem(current)

    try {
      if (current.kind === 'createTask') {
        const p = current.payload
        const created = await api.createTask(
          {
            projectId: p.projectId,
            projectKey: p.projectKey,
            title: p.title,
            descriptionMd: p.descriptionMd,
            emoji: p.emoji,
            stateId: p.stateId,
            initialCategory: p.initialCategory,
            priority: p.priority,
            parentTaskId: p.parentTaskId ? resolvePendingTaskId(p.parentTaskId) : undefined,
            assigneePrincipalId: p.assigneePrincipalId,
            cycleId: p.cycleId,
            labelIds: p.labelIds
          },
          { idempotencyKey: current.idempotencyKey }
        )
        items.value = items.value.filter(i => i.id !== current.id)
        await removePersistedItem(current.id)
        await applyTempIdRewrite(p.tempId, created)
        return 'done'
      }

      if (current.kind === 'updateTask') {
        const p = current.payload
        const targetId = resolvePendingTaskId(p.taskId)
        const updated = await api.updateTask(targetId, {
          title: p.title,
          descriptionMd: p.descriptionMd,
          emoji: p.emoji,
          stateId: p.stateId,
          targetCategory: p.targetCategory,
          resolution: p.resolution,
          priority: p.priority,
          sortOrder: p.sortOrder,
          assigneePrincipalId: p.assigneePrincipalId,
          clearAssignee: p.clearAssignee,
          parentTaskId: p.parentTaskId ? resolvePendingTaskId(p.parentTaskId) : undefined,
          clearParent: p.clearParent,
          moveToProjectId: p.moveToProjectId,
          newShortKey: p.newShortKey,
          summaryComment: p.summaryComment,
          expectedUpdatedAt: p.expectedUpdatedAt,
          labelIds: p.labelIds,
          addLabelIds: p.addLabelIds,
          removeLabelIds: p.removeLabelIds
        })
        await cache.writeCachedTaskDetail(updated)
        await cache.replaceTaskInCachedLists(toTaskEntity(updated))
        items.value = items.value.filter(i => i.id !== current.id)
        await removePersistedItem(current.id)
        return 'done'
      }

      if (current.kind === 'addComment') {
        const p = current.payload
        const targetId = resolvePendingTaskId(p.taskId)
        await api.addComment(targetId, p.contentMd, { idempotencyKey: current.idempotencyKey })
        items.value = items.value.filter(i => i.id !== current.id)
        await removePersistedItem(current.id)
        try {
          const refreshed = await api.getTask(targetId)
          await cache.writeCachedTaskDetail(refreshed)
        } catch {
          // 刷新失败时保留本地状态，下次打开详情再由 SWR 同步
        }
        return 'done'
      }

      if (current.kind === 'addSubtask') {
        const p = current.payload
        const parentId = resolvePendingTaskId(p.parentTaskId)
        const created = await api.createTask(
          {
            projectId: p.projectId,
            parentTaskId: parentId,
            title: p.title
          },
          { idempotencyKey: current.idempotencyKey }
        )
        items.value = items.value.filter(i => i.id !== current.id)
        await removePersistedItem(current.id)
        await applyTempIdRewrite(p.tempId, created)
        return 'done'
      }

      return 'done'
    } catch (err) {
      if (isTransientOfflineError(err)) {
        current.status = 'pending'
        current.error = err instanceof Error ? err.message : '网络中断，等待重试'
        current.updatedAt = Date.now()
        await persistItem(current)
        return 'retry'
      }

      const conflict = extractContentConflict(err)
      if (conflict && current.kind === 'updateTask') {
        const p = current.payload
        current.status = 'conflict'
        current.error = '标题或正文与云端最新内容冲突'
        current.conflict = {
          ...conflict,
          localTitle: p.title,
          localDescriptionMd: p.descriptionMd,
          baseTitle: p.baseTitle,
          baseDescriptionMd: p.baseDescriptionMd
        }
        current.updatedAt = Date.now()
        await persistItem(current)
        return 'conflict'
      }

      current.status = 'failed'
      current.error = err instanceof Error ? err.message : '同步失败'
      current.updatedAt = Date.now()
      await persistItem(current)
      return 'failed'
    }
  }

  async function flushQueue(opts?: { includeFailed?: boolean }) {
    if (syncInFlight) return syncInFlight
    if (typeof navigator !== 'undefined' && !navigator.onLine) return

    syncInFlight = (async () => {
      await hydrateOutbox()
      const targets = sortOutboxFifo(items.value).filter(
        i => i.status === 'pending' || (opts?.includeFailed && i.status === 'failed')
      )
      if (targets.length === 0) return

      syncing.value = true
      try {
        const sessionStatus = await api.authClient.ensureFreshSession()
        if (sessionStatus === 'unauthorized' || sessionStatus === 'transient') {
          return
        }

        for (const item of targets) {
          const live = items.value.find(i => i.id === item.id)
          if (!live) continue
          // 若前序 createTask 尚未成功同步，跳过依赖其 tempId 的后续操作，避免带 local- 请求连锁 404
          if (hasUnresolvedLocalReference(live, resolvePendingTaskId)) {
            continue
          }
          const result = await executeSingleItem(live)
          if (result === 'retry') {
            break
          }
        }
      } finally {
        syncing.value = false
        syncInFlight = null
      }
    })()

    return syncInFlight
  }

  async function retryItem(id: string) {
    const target = items.value.find(i => i.id === id)
    if (!target) return
    target.status = 'pending'
    target.error = undefined
    target.updatedAt = Date.now()
    await persistItem(target)
    await flushQueue()
  }

  async function discardItem(id: string) {
    const target = items.value.find(i => i.id === id)
    items.value = items.value.filter(i => i.id !== id)
    await removePersistedItem(id)
    if (target?.kind === 'createTask') {
      await cache.removeCachedTask(target.payload.tempId)
    }
    if (target?.kind === 'updateTask' && target.conflict?.task) {
      await cache.writeCachedTaskDetail(target.conflict.task)
      await cache.replaceTaskInCachedLists(toTaskEntity(target.conflict.task))
      lastServerAppliedTask.value = {
        task: target.conflict.task,
        seq: (lastServerAppliedTask.value?.seq ?? 0) + 1
      }
    }
  }

  async function resolveConflictOverwrite(id: string) {
    const idx = items.value.findIndex(i => i.id === id)
    if (idx < 0) return
    const updated = applyForceOverwrite(items.value[idx]!)
    items.value.splice(idx, 1, updated)
    await persistItem(updated)
    await flushQueue()
  }

  async function resolveConflictUseServer(id: string) {
    await discardItem(id)
    toast.add({ title: '已采用云端最新版本', color: 'neutral' })
  }

  async function copyConflictLocal(item: { conflict?: { localTitle?: string; localDescriptionMd?: string } }) {
    if (!item.conflict || typeof navigator === 'undefined' || !navigator.clipboard) return
    const parts: string[] = []
    if (item.conflict.localTitle !== undefined) parts.push(`标题：${item.conflict.localTitle}`)
    if (item.conflict.localDescriptionMd !== undefined) parts.push(item.conflict.localDescriptionMd)
    try {
      await navigator.clipboard.writeText(parts.join('\n\n'))
      toast.add({ title: '已复制本地内容到剪贴板', color: 'success' })
    } catch {
      toast.add({ title: '复制失败', color: 'error' })
    }
  }

  function bindAutoSyncListeners() {
    if (typeof window === 'undefined' || syncListenersBound) return
    syncListenersBound = true
    const trigger = () => {
      if (document.visibilityState === 'hidden') return
      if (!navigator.onLine) return
      void flushQueue()
    }
    window.addEventListener('online', trigger)
    document.addEventListener('visibilitychange', trigger)
  }

  function notifyOnlineRequired(actionName = '该操作') {
    toast.add({
      title: '需联网操作',
      description: `${actionName}暂不支持离线执行，请恢复网络后重试。`,
      color: 'warning'
    })
  }

  return {
    items: readonly(items),
    drawerOpen,
    syncing: readonly(syncing),
    lastServerAppliedTask: shallowReadonly(lastServerAppliedTask),
    pendingCount,
    failedCount,
    conflictCount,
    totalAttentionCount,
    hasPendingForTask,
    hydrateOutbox,
    enqueueCreateTask,
    enqueueUpdateTask,
    enqueueContentConflict,
    enqueueAddComment,
    enqueueAddSubtask,
    flushQueue,
    retryItem,
    discardItem,
    resolveConflictOverwrite,
    resolveConflictUseServer,
    copyConflictLocal,
    bindAutoSyncListeners,
    notifyOnlineRequired
  }
}

export function isOfflineNow(): boolean {
  return typeof navigator !== 'undefined' && !navigator.onLine
}
