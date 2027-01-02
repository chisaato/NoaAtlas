import { buildTaskDetailFromEntity, toTaskEntity } from '~/composables/useAtlasCache'
import { isOfflineNow } from '~/composables/useOfflineSync'
import {
  getTaskRouteKey,
  type TaskDetail,
  type TaskItem,
  type TaskLabelItem,
  type TaskLinkDirection,
  type TaskPriority
} from '~/types/atlas'
import { isTransientAuthError, isUnauthorizedError } from '~/utils/authError'
import { extractContentConflict, isLocalTaskId, isTransientOfflineError } from '~/utils/offlineOutbox'
import { extractWorkspaceIdFromParam, getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

/**
 * 深模块：收拢任务详情页的数据加载、SWR 水合、409 冲突处理、动态流游标续翻与实体变更。
 */
export function useTaskDetailSession(taskIdParam: ComputedRef<string>) {
  const route = useRoute()
  const router = useRouter()
  const toast = useToast()
  const api = useAtlasApi()
  const ws = useAtlasWorkspace()
  const cache = useAtlasCache()
  const sync = useOfflineSync()

  const task = ref<TaskDetail | null>(null)
  const linkCandidates = ref<TaskItem[]>([])
  const projectLabels = ref<TaskLabelItem[]>([])
  const loading = ref(true)
  const detailPending = ref(false)
  const loadingMoreActivities = ref(false)
  const loadMoreActivitiesError = ref<string | null>(null)
  const saveState = ref<'idle' | 'saving' | 'saved' | 'error'>('idle')
  const serverResetSeq = ref(0)
  const loadError = ref<string | null>(null)

  let latestLoadSeq = 0
  let saveResetTimer: ReturnType<typeof setTimeout> | null = null

  async function syncCanonicalRoute(detail: TaskDetail) {
    const canonical = getTaskRouteKey(detail)
    const routeWsId = extractWorkspaceIdFromParam(route.params.wsId)
    const targetWsId = detail.workspaceId || routeWsId || ws.activeWorkspaceId.value
    if (detail.workspaceId && routeWsId && detail.workspaceId.toLowerCase() !== routeWsId.toLowerCase()) {
      await ws.syncWorkspaceFromRoute(detail.workspaceId)
    }
    if (targetWsId) {
      const targetPath = getWorkspaceTaskPath(targetWsId, canonical || detail.id)
      if (route.path !== targetPath) {
        await router.replace(targetPath)
      }
      return
    }
    if (canonical && taskIdParam.value !== canonical) {
      await router.replace(`/tasks/${encodeURIComponent(canonical)}`)
    }
  }

  async function loadLinkCandidates(projectId: string, seq: number) {
    try {
      const list = await api.listTasks({
        projectId,
        includeSubtree: true,
        limit: 100
      })
      if (seq === latestLoadSeq) {
        linkCandidates.value = list
      }
    } catch {
      // 候选列表失败不影响正文阅读与编辑
    }
  }

  async function loadProjectLabels(projectId: string, seq: number) {
    try {
      const list = await api.listLabels(projectId)
      if (seq === latestLoadSeq) {
        projectLabels.value = list
      }
    } catch {
      // 标签列表失败不影响详情主内容阅读
    }
  }

  async function loadTask(opts?: { force?: boolean }) {
    if (!taskIdParam.value) return
    const seq = ++latestLoadSeq
    const paramKey = taskIdParam.value

    // 1) 同步尝试内存热缓存（完整详情优先，其次列表实体预览）
    let hasFullCache = false
    let hasPreview = false
    const syncDetail = cache.getCachedTaskDetailSync(paramKey)
    if (syncDetail) {
      task.value = syncDetail
      hasFullCache = true
    } else {
      const syncEntity = cache.getCachedTaskEntitySync(paramKey)
      if (syncEntity) {
        task.value = buildTaskDetailFromEntity(syncEntity)
        hasPreview = true
      } else {
        const storedDetail = await cache.readCachedTaskDetail(paramKey)
        if (seq !== latestLoadSeq) return
        if (storedDetail) {
          task.value = storedDetail
          hasFullCache = true
        } else {
          const storedEntity = await cache.readCachedTaskEntity(paramKey)
          if (seq !== latestLoadSeq) return
          if (storedEntity) {
            task.value = buildTaskDetailFromEntity(storedEntity)
            hasPreview = true
          }
        }
      }
    }

    loading.value = !hasFullCache && !hasPreview
    detailPending.value = !hasFullCache && hasPreview
    loadingMoreActivities.value = false
    loadMoreActivitiesError.value = null
    loadError.value = null

    const revalidateKey = `detail:${task.value?.id ?? paramKey.toUpperCase()}`
    if (isLocalTaskId(paramKey)) {
      loading.value = false
      detailPending.value = false
      return
    }
    if (!opts?.force && hasFullCache && !cache.shouldRevalidate(revalidateKey)) {
      if (task.value?.projectId) {
        void loadLinkCandidates(task.value.projectId, seq)
        void loadProjectLabels(task.value.projectId, seq)
      }
      return
    }

    try {
      if (!ws.meta.value.loaded) {
        await ws.hydrateCachedMetadata()
        if (!ws.meta.value.loaded) {
          await ws.refreshMetadata()
        } else {
          void ws.refreshMetadata()
        }
      }
      const detail = await api.getTask(paramKey)
      if (seq !== latestLoadSeq) return
      task.value = detail
      detailPending.value = false
      loading.value = false
      cache.markRevalidated(`detail:${detail.id}`)
      void cache.writeCachedTaskDetail(detail)
      void cache.replaceTaskInCachedLists(toTaskEntity(detail))
      await syncCanonicalRoute(detail)
      void loadLinkCandidates(detail.projectId, seq)
      void loadProjectLabels(detail.projectId, seq)
    } catch (err) {
      if (seq !== latestLoadSeq) return
      if (isUnauthorizedError(err)) {
        await router.replace(`/login?redirect=${encodeURIComponent(route.fullPath)}`)
        return
      }
      if (isTransientAuthError(err)) {
        detailPending.value = false
        loadError.value = task.value ? null : (err instanceof Error ? err.message : '网络瞬断')
        return
      }
      if (!task.value) {
        loadError.value = err instanceof Error ? err.message : '读取任务失败'
      }
      detailPending.value = false
    } finally {
      if (seq === latestLoadSeq) {
        loading.value = false
      }
    }
  }

  async function handlePatch(idOrKey: string, payload: Record<string, unknown>, done?: (ok: boolean) => void) {
    if (saveResetTimer) clearTimeout(saveResetTimer)
    saveState.value = 'saving'
    const currentTask = task.value
    const modifiesContent = 'title' in payload || 'descriptionMd' in payload
    const requestPayload: Record<string, unknown> = {
      ...payload,
      ...(modifiesContent && currentTask?.updatedAt && !isLocalTaskId(idOrKey)
        ? { expectedUpdatedAt: currentTask.updatedAt }
        : {})
    }

    const enqueueLocal = async () => {
      if (currentTask) {
        task.value = {
          ...currentTask,
          ...(typeof payload.title === 'string' ? { title: payload.title } : {}),
          ...(typeof payload.descriptionMd === 'string' ? { descriptionMd: payload.descriptionMd } : {}),
          ...(typeof payload.priority === 'string' ? { priority: payload.priority as TaskPriority } : {}),
          ...(typeof payload.stateId === 'string' ? { stateId: payload.stateId } : {})
        }
      }
      await sync.enqueueUpdateTask(
        {
          taskId: idOrKey,
          ...requestPayload,
          baseTitle: currentTask?.title,
          baseDescriptionMd: currentTask?.descriptionMd ?? null
        },
        currentTask ? `${currentTask.displayKey} ${currentTask.title}` : idOrKey
      )
      saveState.value = 'saved'
      done?.(true)
      toast.add({ title: '已暂存修改，恢复联网后自动同步', color: 'warning' })
    }

    try {
      if (isOfflineNow() || isLocalTaskId(idOrKey)) {
        await enqueueLocal()
        return
      }
      const updated = await api.updateTask(idOrKey, requestPayload)
      task.value = updated
      void cache.writeCachedTaskDetail(updated)
      void cache.replaceTaskInCachedLists(toTaskEntity(updated))
      saveState.value = 'saved'
      done?.(true)
      saveResetTimer = setTimeout(() => {
        if (saveState.value === 'saved') saveState.value = 'idle'
      }, 2000)
      await syncCanonicalRoute(updated)
      await ws.refreshMetadata({ force: true })
    } catch (err) {
      if (isTransientOfflineError(err)) {
        await enqueueLocal()
        return
      }
      const conflict = extractContentConflict(err)
      if (conflict) {
        await sync.enqueueContentConflict(
          {
            taskId: idOrKey,
            ...requestPayload,
            baseTitle: currentTask?.title,
            baseDescriptionMd: currentTask?.descriptionMd ?? null
          },
          currentTask ? `${currentTask.displayKey} ${currentTask.title}` : idOrKey,
          conflict
        )
        saveState.value = 'error'
        done?.(false)
        toast.add({
          title: '检测到正文冲突',
          description: '已在同步队列抽屉中打开对比，请选择覆盖或采用云端版本。',
          color: 'warning'
        })
        return
      }
      saveState.value = 'error'
      done?.(false)
      toast.add({ title: '更新失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    }
  }

  async function handleDelete(idOrKey: string) {
    if (isOfflineNow() || isLocalTaskId(idOrKey)) {
      sync.notifyOnlineRequired('删除任务')
      return
    }
    try {
      await api.deleteTask(idOrKey)
      toast.add({ title: '任务已删除', color: 'neutral' })
      await ws.refreshMetadata({ force: true })
      void router.push('/')
    } catch (err) {
      toast.add({ title: '删除失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    }
  }

  async function handleLoadMoreActivities() {
    const current = task.value
    if (!current || loadingMoreActivities.value || !current.activitiesHasMore || !current.activitiesNextCursor) {
      return
    }
    if (isOfflineNow() || isLocalTaskId(current.id)) {
      sync.notifyOnlineRequired('加载更早动态')
      return
    }

    const targetTaskId = current.id
    const cursor = current.activitiesNextCursor
    loadingMoreActivities.value = true
    loadMoreActivitiesError.value = null

    try {
      const page = await api.listTaskActivities(targetTaskId, { cursor, limit: 30 })
      if (!task.value || task.value.id !== targetTaskId) return
      const existingIds = new Set(task.value.activities.map(a => a.id))
      const appended = page.items.filter(a => !existingIds.has(a.id))
      const updated: TaskDetail = {
        ...task.value,
        activities: [...task.value.activities, ...appended],
        activitiesHasMore: page.hasMore,
        activitiesNextCursor: page.nextCursor ?? null
      }
      task.value = updated
      void cache.writeCachedTaskDetail(updated)
    } catch (err) {
      if (task.value?.id !== targetTaskId) return
      loadMoreActivitiesError.value = err instanceof Error ? err.message : '加载更早动态失败，请重试'
    } finally {
      if (!task.value || task.value.id === targetTaskId) {
        loadingMoreActivities.value = false
      }
    }
  }

  async function handleComment(idOrKey: string, contentMd: string, done?: (ok: boolean) => void) {
    const queueComment = async () => {
      const optimisticActivity = await sync.enqueueAddComment(idOrKey, contentMd, task.value?.displayKey ?? idOrKey)
      if (task.value) {
        task.value = {
          ...task.value,
          activities: [optimisticActivity, ...task.value.activities]
        }
      }
      toast.add({ title: '评论已暂存，联网后自动同步', color: 'warning' })
      done?.(true)
    }

    try {
      if (isOfflineNow() || isLocalTaskId(idOrKey)) {
        await queueComment()
        return
      }
      await api.addComment(idOrKey, contentMd)
      const refreshed = await api.getTask(idOrKey)
      task.value = refreshed
      void cache.writeCachedTaskDetail(refreshed)
      done?.(true)
    } catch (err) {
      if (isTransientOfflineError(err)) {
        await queueComment()
        return
      }
      toast.add({ title: '发送失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
      done?.(false)
    }
  }

  async function handleAddChild(parentId: string, projectId: string, title: string) {
    const queueChild = async () => {
      const optimisticSubtask = await sync.enqueueAddSubtask(parentId, projectId, title)
      if (task.value) {
        task.value = {
          ...task.value,
          childTotal: task.value.childTotal + 1,
          children: [...task.value.children, optimisticSubtask]
        }
      }
      toast.add({ title: '子任务已暂存，联网后自动同步', color: 'warning' })
    }

    try {
      if (isOfflineNow() || isLocalTaskId(parentId)) {
        await queueChild()
        return
      }
      await api.createTask({ projectId, parentTaskId: parentId, title })
      const refreshed = await api.getTask(parentId)
      task.value = refreshed
      void cache.writeCachedTaskDetail(refreshed)
      await ws.refreshMetadata({ force: true })
    } catch (err) {
      if (isTransientOfflineError(err)) {
        await queueChild()
        return
      }
      toast.add({ title: '添加子任务失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    }
  }

  async function handleAddLink(
    sourceKey: string,
    targetKey: string,
    options: { linkTypeKey: string; direction: TaskLinkDirection },
    done: (ok: boolean) => void
  ) {
    if (isOfflineNow() || isLocalTaskId(sourceKey) || isLocalTaskId(targetKey)) {
      done(false)
      sync.notifyOnlineRequired('建立任务依赖关联')
      return
    }
    try {
      await api.addLink(sourceKey, targetKey, options)
      done(true)
      task.value = await api.getTask(sourceKey)
    } catch (err) {
      done(false)
      toast.add({ title: '连线被拒绝', description: err instanceof Error ? err.message : '检测到依赖成环', color: 'error' })
    }
  }

  async function handleRemoveLink(
    sourceKey: string,
    targetKey: string,
    options: { linkTypeKey: string; direction: TaskLinkDirection }
  ) {
    if (isOfflineNow() || isLocalTaskId(sourceKey) || isLocalTaskId(targetKey)) {
      sync.notifyOnlineRequired('移除任务依赖关联')
      return
    }
    try {
      await api.removeLink(sourceKey, targetKey, options)
      if (task.value) {
        task.value = await api.getTask(task.value.id)
      }
    } catch (err) {
      toast.add({ title: '移除关联失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    }
  }

  async function handleToggleCycle(cycleId: string, taskKey: string, attached: boolean) {
    try {
      if (attached) {
        await api.removeTaskFromCycle(cycleId, taskKey)
      } else {
        await api.addTaskToCycle(cycleId, taskKey)
      }
      task.value = await api.getTask(taskKey)
      await ws.refreshMetadata()
    } catch (err) {
      toast.add({ title: '更新 Cycle 失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    }
  }

  watch(
    () => sync.lastServerAppliedTask.value,
    (applied) => {
      if (!applied || !task.value) return
      if (applied.task.id !== task.value.id) return
      task.value = applied.task
      serverResetSeq.value += 1
    }
  )

  onBeforeUnmount(() => {
    if (saveResetTimer) clearTimeout(saveResetTimer)
  })

  return {
    task,
    linkCandidates,
    projectLabels,
    loading,
    detailPending,
    loadingMoreActivities,
    loadMoreActivitiesError,
    saveState,
    serverResetSeq,
    loadError,
    loadTask,
    handlePatch,
    handleDelete,
    handleLoadMoreActivities,
    handleComment,
    handleAddChild,
    handleAddLink,
    handleRemoveLink,
    handleToggleCycle
  }
}
