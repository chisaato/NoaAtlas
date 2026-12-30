import { toTaskEntity } from './useAtlasCache'
import { resolvePendingTaskId } from './useOfflineSync'
import { deleteOfflineRecord, listOfflineRecordsByNamespace, writeOfflineRecord } from '~/utils/offlineDb'
import {
  applyForceOverwrite,
  hasUnresolvedLocalReference,
  isLocalTaskId,
  rewriteOutboxReferences,
  sortOutboxFifo,
  type OutboxItem
} from '~/utils/offlineOutbox'
import { clearTaskDetailDraft } from '~/utils/pagePersistence'
import {
  computeSyncDiff,
  type SyncDiffDecision,
  type SyncDiffItem
} from '~/utils/syncDiffEngine'

export type SyncDiffPhase = 'idle' | 'no_pending_changes' | 'checked' | 'applied'

export interface SyncApplyErrorItem {
  id: string
  title: string
  message: string
}

export interface SyncApplySummary {
  pushed: number
  usedServer: number
  discarded: number
  kept: number
  skipped: number
  failed: number
  errors: SyncApplyErrorItem[]
}

export function useLocalStorageSyncDiff() {
  const api = useAtlasApi()
  const cache = useAtlasCache()
  const ws = useAtlasWorkspace()
  const sync = useOfflineSync()
  const inspector = useLocalStorageInspector()
  const composer = useTaskComposer()
  const pwa = usePwa()
  const toast = useToast()

  const checking = useState<boolean>('atlas-sync-diff-checking', () => false)
  const applying = useState<boolean>('atlas-sync-diff-applying', () => false)
  const refreshingCache = useState<boolean>('atlas-sync-diff-refreshing-cache', () => false)
  const phase = useState<SyncDiffPhase>('atlas-sync-diff-phase', () => 'idle')
  const diffItems = useState<SyncDiffItem[]>('atlas-sync-diff-items', () => [])
  const decisions = useState<Record<string, SyncDiffDecision>>('atlas-sync-diff-decisions', () => ({}))
  const lastSummary = useState<SyncApplySummary | null>('atlas-sync-diff-summary', () => null)
  const checkError = useState<string | null>('atlas-sync-diff-error', () => null)

  const unresolvedConflictCount = computed(() =>
    diffItems.value.filter(item => item.status === 'conflict' && decisions.value[item.id] === 'unresolved').length
  )

  const hasBlockingUnresolved = computed(() => unresolvedConflictCount.value > 0)

  const decisionCounts = computed(() => {
    const counts = {
      push: 0,
      use_server: 0,
      discard: 0,
      keep: 0,
      skip: 0,
      unresolved: 0
    }
    for (const item of diffItems.value) {
      const d = decisions.value[item.id] ?? item.defaultDecision
      counts[d] += 1
    }
    return counts
  })

  function setDecision(id: string, decision: SyncDiffDecision) {
    decisions.value = {
      ...decisions.value,
      [id]: decision
    }
  }

  function applyBulkSafePush() {
    const next = { ...decisions.value }
    for (const item of diffItems.value) {
      if (item.status === 'safe_push' && item.allowedDecisions.includes('push')) {
        next[item.id] = 'push'
      }
    }
    decisions.value = next
  }

  function applyBulkKeepOrSkip() {
    const next = { ...decisions.value }
    for (const item of diffItems.value) {
      if (item.allowedDecisions.includes('keep')) {
        next[item.id] = 'keep'
      } else if (item.allowedDecisions.includes('skip')) {
        next[item.id] = 'skip'
      }
    }
    decisions.value = next
  }

  function resetDiffState() {
    phase.value = 'idle'
    diffItems.value = []
    decisions.value = {}
    lastSummary.value = null
    checkError.value = null
  }

  async function runDiffCheck(): Promise<SyncDiffPhase> {
    if (!pwa.isOnline.value) {
      toast.add({
        title: '离线状态无法检查差异',
        description: '请恢复网络连接后再拉取云端最新状态进行对比。',
        color: 'warning'
      })
      return phase.value
    }

    checking.value = true
    checkError.value = null
    lastSummary.value = null
    try {
      await sync.hydrateOutbox(true)
      const inv = await inspector.refreshInventory()
      const hasPending = inv.currentOutbox.length > 0
        || inv.currentTaskDrafts.length > 0
        || Boolean(inv.currentComposerDraft)

      if (!hasPending) {
        diffItems.value = []
        decisions.value = {}
        phase.value = 'no_pending_changes'
        return phase.value
      }

      const sessionStatus = await api.authClient.ensureFreshSession()
      if (sessionStatus === 'unauthorized' || sessionStatus === 'transient') {
        checkError.value = sessionStatus === 'unauthorized'
          ? '登录态已失效，请重新登录后再检查差异'
          : '认证服务暂时不可用，请稍后重试'
        return phase.value
      }

      const computedItems = await computeSyncDiff({
        outbox: inv.currentOutbox,
        taskDrafts: inv.currentTaskDrafts,
        composerDraft: inv.currentComposerDraft,
        fetchTask: taskId => api.getTask(taskId),
        resolveTaskId: resolvePendingTaskId
      })

      const initialDecisions: Record<string, SyncDiffDecision> = {}
      for (const item of computedItems) {
        initialDecisions[item.id] = item.defaultDecision
      }

      diffItems.value = computedItems
      decisions.value = initialDecisions
      phase.value = 'checked'
      return phase.value
    } catch (err) {
      checkError.value = err instanceof Error ? err.message : '检查差异失败'
      toast.add({
        title: '检查差异失败',
        description: checkError.value,
        color: 'error'
      })
      return phase.value
    } finally {
      checking.value = false
    }
  }

  async function refreshCloudCacheOnly(): Promise<void> {
    if (!pwa.isOnline.value) {
      sync.notifyOnlineRequired('刷新云端缓存')
      return
    }
    refreshingCache.value = true
    try {
      await ws.refreshMetadata({ force: true })
      await inspector.refreshInventory()
      toast.add({ title: '云端缓存已刷新', color: 'success' })
    } catch (err) {
      toast.add({
        title: '刷新云端缓存失败',
        description: err instanceof Error ? err.message : '请稍后重试',
        color: 'error'
      })
    } finally {
      refreshingCache.value = false
    }
  }

  async function rewriteTempIdInOutboxStore(
    userId: string,
    workspaceId: string,
    tempId: string,
    realId: string
  ) {
    const records = await listOfflineRecordsByNamespace<OutboxItem>('outbox', userId, workspaceId)
    const items = records.map(r => r.value)
    const rewritten = rewriteOutboxReferences(items, tempId, realId)
    for (let i = 0; i < rewritten.length; i += 1) {
      if (rewritten[i] !== items[i]) {
        const updated = rewritten[i]!
        await writeOfflineRecord('outbox', userId, workspaceId, updated.id, updated, updated.updatedAt)
      }
    }
  }

  async function applySelectedSync(): Promise<SyncApplySummary> {
    const summary: SyncApplySummary = {
      pushed: 0,
      usedServer: 0,
      discarded: 0,
      kept: 0,
      skipped: 0,
      failed: 0,
      errors: []
    }

    if (applying.value) return summary
    if (!pwa.isOnline.value) {
      sync.notifyOnlineRequired('应用所选同步')
      return summary
    }

    const ns = cache.resolveNamespace()
    if (!ns) {
      toast.add({ title: '未定位到当前工作区命名空间', color: 'error' })
      return summary
    }

    applying.value = true
    const sessionTempMap = new Map<string, string>()
    const resolveEffectiveId = (id: string) => sessionTempMap.get(id) ?? resolvePendingTaskId(id)

    try {
      const sessionStatus = await api.authClient.ensureFreshSession()
      if (sessionStatus === 'unauthorized' || sessionStatus === 'transient') {
        toast.add({
          title: '无法应用同步',
          description: sessionStatus === 'unauthorized' ? '登录态已失效，请重新登录' : '认证服务暂不可用',
          color: 'error'
        })
        return summary
      }

      // 1. Outbox 项按 FIFO 顺序执行
      const outboxDiffs = sortOutboxFifo(
        diffItems.value
          .filter(item => item.outboxItem)
          .map(item => item.outboxItem!)
      ).map(ob => diffItems.value.find(d => d.outboxItem?.id === ob.id)!)

      for (const diff of outboxDiffs) {
        const ob = diff.outboxItem!
        const decision = decisions.value[diff.id] ?? diff.defaultDecision

        if (decision === 'skip' || decision === 'unresolved') {
          summary.skipped += 1
          continue
        }

        if (decision === 'use_server' || decision === 'discard') {
          await sync.discardItem(ob.id)
          if (decision === 'use_server' && diff.serverTask && !ob.conflict?.task) {
            await cache.writeCachedTaskDetail(diff.serverTask)
            await cache.replaceTaskInCachedLists(toTaskEntity(diff.serverTask))
          }
          if (decision === 'use_server') {
            summary.usedServer += 1
          } else {
            summary.discarded += 1
          }
          continue
        }

        if (decision === 'push') {
          if (hasUnresolvedLocalReference(ob, resolveEffectiveId)) {
            summary.skipped += 1
            continue
          }

          try {
            if (ob.kind === 'createTask') {
              const p = ob.payload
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
                  parentTaskId: p.parentTaskId ? resolveEffectiveId(p.parentTaskId) : undefined,
                  assigneePrincipalId: p.assigneePrincipalId,
                  cycleId: p.cycleId,
                  labelIds: p.labelIds
                },
                { idempotencyKey: ob.idempotencyKey }
              )
              sessionTempMap.set(p.tempId, created.id)
              await deleteOfflineRecord('outbox', ns.userId, ns.workspaceId, ob.id)
              await rewriteTempIdInOutboxStore(ns.userId, ns.workspaceId, p.tempId, created.id)
              await cache.removeCachedTask(p.tempId)
              await cache.writeCachedTaskDetail(created)
              await cache.prependTaskToCachedLists(created.projectId, toTaskEntity(created))
              summary.pushed += 1
            } else if (ob.kind === 'updateTask') {
              // 若原项为冲突或带过期时间戳，剥离 expectedUpdatedAt 执行显式覆盖
              const normalized = applyForceOverwrite(ob)
              if (normalized.kind !== 'updateTask') continue
              const p = normalized.payload
              const targetId = resolveEffectiveId(p.taskId)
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
                parentTaskId: p.parentTaskId ? resolveEffectiveId(p.parentTaskId) : undefined,
                clearParent: p.clearParent,
                moveToProjectId: p.moveToProjectId,
                newShortKey: p.newShortKey,
                summaryComment: p.summaryComment,
                labelIds: p.labelIds,
                addLabelIds: p.addLabelIds,
                removeLabelIds: p.removeLabelIds
              })
              await cache.writeCachedTaskDetail(updated)
              await cache.replaceTaskInCachedLists(toTaskEntity(updated))
              await deleteOfflineRecord('outbox', ns.userId, ns.workspaceId, ob.id)
              summary.pushed += 1
            } else if (ob.kind === 'addComment') {
              const targetId = resolveEffectiveId(ob.payload.taskId)
              await api.addComment(targetId, ob.payload.contentMd, { idempotencyKey: ob.idempotencyKey })
              await deleteOfflineRecord('outbox', ns.userId, ns.workspaceId, ob.id)
              try {
                const refreshed = await api.getTask(targetId)
                await cache.writeCachedTaskDetail(refreshed)
              } catch {
                // 刷新失败时保留本地缓存
              }
              summary.pushed += 1
            } else if (ob.kind === 'addSubtask') {
              const p = ob.payload
              const parentId = resolveEffectiveId(p.parentTaskId)
              const created = await api.createTask(
                {
                  projectId: p.projectId,
                  parentTaskId: parentId,
                  title: p.title
                },
                { idempotencyKey: ob.idempotencyKey }
              )
              sessionTempMap.set(p.tempId, created.id)
              await deleteOfflineRecord('outbox', ns.userId, ns.workspaceId, ob.id)
              await rewriteTempIdInOutboxStore(ns.userId, ns.workspaceId, p.tempId, created.id)
              await cache.removeCachedTask(p.tempId)
              await cache.writeCachedTaskDetail(created)
              await cache.prependTaskToCachedLists(created.projectId, toTaskEntity(created))
              summary.pushed += 1
            }
          } catch (err) {
            summary.failed += 1
            summary.errors.push({
              id: diff.id,
              title: diff.title,
              message: err instanceof Error ? err.message : '推送失败'
            })
          }
        }
      }

      // 2. 详情草稿按用户选择执行
      const detailDraftDiffs = diffItems.value.filter(item => item.kind === 'detail_draft' && item.detailDraft)
      for (const diff of detailDraftDiffs) {
        const draft = diff.detailDraft!
        const decision = decisions.value[diff.id] ?? diff.defaultDecision

        if (decision === 'keep' || decision === 'skip') {
          summary.kept += 1
          continue
        }

        if (decision === 'discard') {
          clearTaskDetailDraft(ns.userId, ns.workspaceId, draft.taskId)
          if (diff.serverTask) {
            await cache.writeCachedTaskDetail(diff.serverTask)
            await cache.replaceTaskInCachedLists(toTaskEntity(diff.serverTask))
          }
          summary.discarded += 1
          continue
        }

        if (decision === 'push') {
          const targetId = resolveEffectiveId(draft.taskId)
          if (isLocalTaskId(targetId)) {
            summary.skipped += 1
            continue
          }

          try {
            const dirty = new Set(draft.dirtyFields)
            if (dirty.has('title') || dirty.has('description')) {
              const updated = await api.updateTask(targetId, {
                title: dirty.has('title') ? draft.title : undefined,
                descriptionMd: dirty.has('description') ? draft.descriptionMd : undefined
              })
              await cache.writeCachedTaskDetail(updated)
              await cache.replaceTaskInCachedLists(toTaskEntity(updated))
            }

            if (dirty.has('comment') && draft.comment?.trim()) {
              await api.addComment(targetId, draft.comment.trim())
            }

            if (dirty.has('childTitle') && draft.childTitle?.trim()) {
              const projectId = diff.serverTask?.projectId ?? ws.activeProject.value?.id
              if (!projectId) {
                throw new Error('缺少所属项目 ID，无法创建子任务')
              }
              const createdChild = await api.createTask({
                projectId,
                parentTaskId: targetId,
                title: draft.childTitle.trim()
              })
              await cache.writeCachedTaskDetail(createdChild)
              await cache.prependTaskToCachedLists(createdChild.projectId, toTaskEntity(createdChild))
            }

            clearTaskDetailDraft(ns.userId, ns.workspaceId, draft.taskId)
            try {
              const refreshed = await api.getTask(targetId)
              await cache.writeCachedTaskDetail(refreshed)
            } catch {
              // 忽略次要刷新失败
            }
            summary.pushed += 1
          } catch (err) {
            summary.failed += 1
            summary.errors.push({
              id: diff.id,
              title: diff.title,
              message: err instanceof Error ? err.message : '提交详情草稿失败'
            })
          }
        }
      }

      // 3. 新建任务草稿丢弃
      const composerDiff = diffItems.value.find(item => item.kind === 'composer_draft')
      if (composerDiff) {
        const decision = decisions.value[composerDiff.id] ?? composerDiff.defaultDecision
        if (decision === 'discard') {
          composer.clearDraft()
          summary.discarded += 1
        } else {
          summary.kept += 1
        }
      }

      // 4. 强刷元数据、Outbox 与存储盘点
      await sync.hydrateOutbox(true)
      if (pwa.isOnline.value) {
        try {
          await ws.refreshMetadata({ force: true })
        } catch {
          // 刷新元数据失败不阻断汇总展示
        }
      }
      await inspector.refreshInventory()

      lastSummary.value = summary
      phase.value = 'applied'

      toast.add({
        title: summary.failed > 0 ? '部分同步未完成' : '所选同步已应用',
        description: `已推送 ${summary.pushed} · 采用云端 ${summary.usedServer} · 已丢弃 ${summary.discarded} · 暂留 ${summary.kept} · 跳过 ${summary.skipped}${summary.failed > 0 ? ` · 失败 ${summary.failed}` : ''}`,
        color: summary.failed > 0 ? 'warning' : 'success'
      })

      return summary
    } finally {
      applying.value = false
    }
  }

  return {
    checking: readonly(checking),
    applying: readonly(applying),
    refreshingCache: readonly(refreshingCache),
    phase: readonly(phase),
    diffItems: shallowReadonly(diffItems),
    decisions: readonly(decisions),
    lastSummary: shallowReadonly(lastSummary),
    checkError: readonly(checkError),
    unresolvedConflictCount,
    hasBlockingUnresolved,
    decisionCounts,
    setDecision,
    applyBulkSafePush,
    applyBulkKeepOrSkip,
    resetDiffState,
    runDiffCheck,
    refreshCloudCacheOnly,
    applySelectedSync
  }
}
