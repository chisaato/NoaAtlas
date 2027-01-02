import type { BoardColumnPaginationState } from '~/components/TaskBoardView.vue'
import {
  clampPageNumber,
  DEFAULT_LIST_PAGE_SIZE,
  normalizeListPageSize,
  type ListPageSize,
  type ListTasksParams
} from '~/api/tasks'
import { buildStarMapCacheKey, buildTaskQueryCacheKey } from '~/composables/useAtlasCache'
import { useStarMapView } from '~/composables/useStarMapView'
import {
  applyStarMapSnapshotStatus,
  buildStarMapOverviewRefreshRequest,
  buildStarMapRequest,
  isStarMapSnapshotPending,
  shouldPollStarMapSnapshot,
  STARMAP_SNAPSHOT_POLL_INTERVAL_MS
} from '~/utils/starMapView'
import { canLoadWorkspaceFeed, isScopeValidForWorkspace } from '~/utils/workspaceScope'
import { isOfflineNow } from '~/composables/useOfflineSync'
import { buildEffectiveTaskJql, filterTasksByLabelIdsOr } from '~/utils/labelFilterJql'
import {
  createEmptyStarMapGraph,
  normalizeStarMapGraph,
  type StarMapGraph,
  type StateCategory,
  type TaskItem,
  type TaskPriority
} from '~/types/atlas'
import { isTransientOfflineError } from '~/utils/offlineOutbox'
import { mapSortFieldToServer } from '~/utils/taskSorting'
import {
  formatStrictTransitionHint,
  getAllowedTargetStates,
  resolveFullWorkflowForProject
} from '~/utils/workflowTransitions'

export const LIST_PAGE_SIZE = DEFAULT_LIST_PAGE_SIZE
export const BOARD_ACTIVE_COLUMN_PAGE_SIZE = 50
export const BOARD_CLOSED_COLUMN_PAGE_SIZE = 30
export const STARMAP_SAFE_NODE_LIMIT = 150

const BOARD_CATEGORIES: StateCategory[] = ['Open', 'Active', 'Closed']

interface BoardColumnCursorState extends BoardColumnPaginationState {
  nextCursor: string | null
}

function createEmptyBoardColumnState(): BoardColumnCursorState {
  return {
    nextCursor: null,
    hasMore: false,
    loadingMore: false,
    totalCount: null,
    error: null
  }
}

function mergeUniqueTasks(existing: TaskItem[], incoming: TaskItem[]): TaskItem[] {
  if (incoming.length === 0) return existing
  const seen = new Set(existing.map(t => t.id))
  const merged = existing.slice()
  for (const item of incoming) {
    if (!seen.has(item.id)) {
      seen.add(item.id)
      merged.push(item)
    }
  }
  return merged
}

/**
 * 深模块：封装工作台三视图（列表无限滚动、看板按列分页、星图防爆）的数据拉取、IndexedDB 首屏缓存与 SWR 重校验。
 */
export function useWorkspaceTaskFeed(options: {
  searchText: Ref<string>
  hasActiveFilter: ComputedRef<boolean>
}) {
  const api = useAtlasApi()
  const ws = useAtlasWorkspace()
  const cache = useAtlasCache()
  const sync = useOfflineSync()
  const toast = useToast()

  const tasks = ref<TaskItem[]>([])
  const starMap = ref<StarMapGraph>(createEmptyStarMapGraph())
  const starMapView = useStarMapView()
  const starMapIncludeClosed = starMapView.includeClosed
  const forceRenderLargeGraph = ref(false)
  const loading = ref(false)
  const jqlError = ref<string | null>(null)

  const listPage = ref(1)
  const listPageSize = ref<ListPageSize>(DEFAULT_LIST_PAGE_SIZE)
  const listTotalCount = ref<number | null>(null)
  const listTotalPages = ref(0)

  const boardColumns = reactive<Record<StateCategory, BoardColumnCursorState>>({
    Open: createEmptyBoardColumnState(),
    Active: createEmptyBoardColumnState(),
    Closed: createEmptyBoardColumnState()
  })

  // 星图子集裁剪：当叠加了 View / Ready / JQL / 搜索词时，仅展示当前子集的节点与内部边
  const scopedStarMap = computed<StarMapGraph>(() => {
    // Focus 为单任务实时关联，不叠加列表筛选裁剪
    if (!options.hasActiveFilter.value || starMapView.rootTask.value) {
      return starMap.value
    }
    const allowedIds = new Set(tasks.value.map(t => t.id))
    return {
      ...starMap.value,
      nodes: starMap.value.nodes.filter(n => allowedIds.has(n.id)),
      edges: starMap.value.edges.filter(e => allowedIds.has(e.source) && allowedIds.has(e.target))
    }
  })

  const starMapExceedsLimit = computed(() =>
    scopedStarMap.value.nodes.length > STARMAP_SAFE_NODE_LIMIT && !forceRenderLargeGraph.value
  )

  const boardColumnPagination = computed<Partial<Record<StateCategory, BoardColumnPaginationState>>>(() => ({
    Open: {
      hasMore: boardColumns.Open.hasMore,
      loadingMore: boardColumns.Open.loadingMore,
      totalCount: boardColumns.Open.totalCount,
      error: boardColumns.Open.error
    },
    Active: {
      hasMore: boardColumns.Active.hasMore,
      loadingMore: boardColumns.Active.loadingMore,
      totalCount: boardColumns.Active.totalCount,
      error: boardColumns.Active.error
    },
    Closed: {
      hasMore: boardColumns.Closed.hasMore,
      loadingMore: boardColumns.Closed.loadingMore,
      totalCount: boardColumns.Closed.totalCount,
      error: boardColumns.Closed.error
    }
  }))

  const headerCountText = computed(() => {
    if (ws.displayMode.value === 'starmap') {
      const shown = scopedStarMap.value.nodes.length
      const total = starMap.value.totalNodeCount
      if (!options.hasActiveFilter.value && total > shown) {
        return `${shown}/${total} 节点`
      }
      return `${shown} 节点`
    }
    if (ws.displayMode.value === 'board') {
      const hasAnyTotal = BOARD_CATEGORIES.some(c => boardColumns[c].totalCount !== null)
      if (hasAnyTotal) {
        const total = BOARD_CATEGORIES.reduce((sum, c) => sum + (boardColumns[c].totalCount ?? 0), 0)
        const hasMoreAny = BOARD_CATEGORIES.some(c => boardColumns[c].hasMore)
        if (hasMoreAny || total > tasks.value.length) {
          return `${tasks.value.length}/${total} 条`
        }
        return `${total} 条`
      }
      return `${tasks.value.length} 条`
    }
    return `${listTotalCount.value ?? tasks.value.length} 条`
  })

  let requestSeq = 0

  function resetListPagination() {
    listTotalCount.value = null
    listTotalPages.value = 0
  }

  function hydrateListPagination(saved?: { listPage?: number; listPageSize?: 20 | 50 | 100 } | null) {
    if (!saved) return
    if (typeof saved.listPage === 'number' && saved.listPage >= 1) {
      listPage.value = Math.floor(saved.listPage)
    }
    if (saved.listPageSize !== undefined) {
      listPageSize.value = normalizeListPageSize(saved.listPageSize)
    }
  }

  function resetListPage() {
    listPage.value = 1
  }

  function scrollMainPanelToTop() {
    if (typeof document === 'undefined') return
    const el = document.querySelector<HTMLElement>('#atlas-main-panel [data-slot="body"]')
    if (el) {
      el.scrollTo({ top: 0, behavior: 'smooth' })
    }
  }

  function resetBoardPagination() {
    for (const cat of BOARD_CATEGORIES) {
      Object.assign(boardColumns[cat], createEmptyBoardColumnState())
    }
  }

  function resolveSelectedLabelNames(): string[] {
    if (ws.selectedLabelIds.value.length === 0) return []
    const byId = new Map(ws.availableLabels.value.map(l => [l.id, l.name]))
    return ws.selectedLabelIds.value
      .map(id => byId.get(id))
      .filter((name): name is string => Boolean(name))
  }

  function buildBaseTaskQueryParams(): ListTasksParams {
    const params: ListTasksParams = {
      q: options.searchText.value.trim() || undefined,
      sortBy: mapSortFieldToServer(ws.sortField.value),
      sortDir: ws.sortDir.value
    }

    if (ws.scopeKind.value === 'project') {
      params.projectId = ws.scopeId.value
      params.includeSubtree = true
    } else {
      params.cycleId = ws.scopeId.value
    }

    const effectiveJql = buildEffectiveTaskJql(ws.appliedJql.value, resolveSelectedLabelNames())
    if (effectiveJql) {
      params.jql = effectiveJql
    }
    if (ws.readyOnly.value) {
      params.readyOnly = true
    }
    return params
  }

  function resolveQuickFilterCategory(): StateCategory | undefined {
    if (ws.appliedJql.value.trim()) return undefined
    if (ws.quickFilter.value === 'active') return 'Active'
    if (ws.quickFilter.value === 'open') return 'Open'
    return undefined
  }

  function resolveBoardCategoriesToFetch(): StateCategory[] {
    const quickCat = resolveQuickFilterCategory()
    if (quickCat) return [quickCat]
    return BOARD_CATEGORIES
  }

  function currentQueryCacheKey(): string {
    const isBoard = ws.displayMode.value === 'board'
    const effectiveJql = buildEffectiveTaskJql(ws.appliedJql.value, resolveSelectedLabelNames()) ?? ''
    const sortedLabelKey = [...ws.selectedLabelIds.value].sort().join(',')
    return buildTaskQueryCacheKey({
      scopeKind: ws.scopeKind.value,
      scopeId: ws.scopeId.value ?? '',
      quickFilter: ws.quickFilter.value,
      readyOnly: ws.readyOnly.value,
      appliedJql: sortedLabelKey ? `${effectiveJql}|lbl:${sortedLabelKey}` : effectiveJql,
      searchText: options.searchText.value,
      displayMode: isBoard ? 'board' : 'list',
      sortField: ws.sortField.value,
      sortDir: ws.sortDir.value,
      page: isBoard ? undefined : listPage.value,
      limit: isBoard ? undefined : listPageSize.value
    })
  }

  function clearFeedState() {
    requestSeq++
    stopStarMapPolling()
    tasks.value = []
    starMap.value = createEmptyStarMapGraph()
    loading.value = false; jqlError.value = null; forceRenderLargeGraph.value = false
    resetListPagination(); resetBoardPagination(); resetListPage()
  }

  async function loadWorkspaceData(opts?: { force?: boolean; forceRefresh?: boolean }) {
    const focusRoot = starMapView.rootTask.value
    const allowed = canLoadWorkspaceFeed({
      loaded: ws.meta.value.loaded, metaWorkspaceId: ws.metaWorkspaceId.value, activeWorkspaceId: ws.activeWorkspaceId.value,
      scopeKind: ws.scopeKind.value, scopeId: ws.scopeId.value, displayMode: ws.displayMode.value,
      focusRoot, projects: ws.meta.value.projects, cycles: ws.meta.value.cycles
    })
    if (!allowed) { clearFeedState(); return }

    const seq = ++requestSeq
    const mode = ws.displayMode.value
    const wantStarMap = mode === 'starmap'
    const wantBoard = mode === 'board'
    const queryKey = currentQueryCacheKey()
    const filterTasks = options.hasActiveFilter.value && !focusRoot
    // Focus 实时溯源不走本地缓存，仅 Overview 快照按时间窗口分桶缓存
    const starMapKey = focusRoot
      ? null
      : buildStarMapCacheKey(ws.scopeKind.value, ws.scopeId.value ?? '', starMapIncludeClosed.value, starMapView.windowDays.value)

    // 先水合内存热缓存或 IndexedDB，实现切页 0ms 秒开
    let hasCached = false
    if (!wantStarMap || filterTasks) {
      const syncTasks = cache.getCachedTaskListSync(queryKey)
      if (syncTasks) {
        tasks.value = isOfflineNow() ? filterTasksByLabelIdsOr(syncTasks, ws.selectedLabelIds.value) : syncTasks
        hasCached = true
      } else {
        const storedTasks = await cache.readCachedTaskList(queryKey)
        if (seq !== requestSeq) return
        if (storedTasks) {
          tasks.value = isOfflineNow() ? filterTasksByLabelIdsOr(storedTasks, ws.selectedLabelIds.value) : storedTasks
          hasCached = true
        }
      }
    }

    if (wantStarMap && starMapKey) {
      const syncGraph = cache.getCachedStarMapSync(starMapKey)
      if (syncGraph) {
        starMap.value = syncGraph
        hasCached = true
      } else {
        const storedGraph = await cache.readCachedStarMap(starMapKey)
        if (seq !== requestSeq) return
        if (storedGraph) {
          starMap.value = storedGraph
          hasCached = true
        }
      }
    }

    loading.value = !hasCached
    jqlError.value = null

    const revalidateKey = `query:${queryKey}:${wantStarMap ? `map:${focusRoot ?? ''}:${starMapIncludeClosed.value}:${starMapView.windowDays.value}:${starMapView.maxDepth.value}:${starMapView.maxFanout.value}` : mode}`
    const snapshotPending = wantStarMap && !focusRoot && isStarMapSnapshotPending(starMap.value.snapshotStatus)
    if (!opts?.force && hasCached && !focusRoot && !snapshotPending && !cache.shouldRevalidate(revalidateKey)) {
      loading.value = false
      return
    }

    try {
      const baseParams = buildBaseTaskQueryParams()
      const quickCat = resolveQuickFilterCategory()

      if (wantStarMap) {
        const [graphData, filteredPage] = await Promise.all([
          api.getStarMap(buildStarMapRequest(
            {
              rootTask: focusRoot,
              maxDepth: starMapView.maxDepth.value,
              maxFanout: starMapView.maxFanout.value,
              windowDays: starMapView.windowDays.value,
              includeClosed: starMapIncludeClosed.value
            },
            ws.scopeId.value ? { kind: ws.scopeKind.value, id: ws.scopeId.value } : null,
            opts?.forceRefresh
          )),
          filterTasks
            ? api.listTasksPage({
                ...baseParams,
                category: quickCat,
                limit: 100,
                includeTotal: true
              })
            : Promise.resolve(null)
        ])

        if (seq !== requestSeq) return

        const normalizedGraph = normalizeStarMapGraph(graphData)
        starMap.value = normalizedGraph
        if (starMapKey) void cache.writeCachedStarMap(starMapKey, normalizedGraph)
        if (filteredPage) {
          tasks.value = filteredPage.items
          listTotalCount.value = filteredPage.totalCount ?? filteredPage.items.length
          void cache.writeCachedTaskList(queryKey, filteredPage.items)
        }
        cache.markRevalidated(revalidateKey)
        return
      }

      if (wantBoard) {
        const categories = resolveBoardCategoriesToFetch()
        const pages = await Promise.all(
          categories.map(cat =>
            api.listTasksPage({
              ...baseParams,
              category: cat,
              limit: cat === 'Closed' ? BOARD_CLOSED_COLUMN_PAGE_SIZE : BOARD_ACTIVE_COLUMN_PAGE_SIZE,
              includeTotal: true
            }).then(page => ({ cat, page }))
          )
        )

        if (seq !== requestSeq) return

        resetListPagination()
        resetBoardPagination()
        let merged: TaskItem[] = []
        for (const { cat, page } of pages) {
          boardColumns[cat].nextCursor = page.nextCursor ?? null
          boardColumns[cat].hasMore = page.hasMore
          boardColumns[cat].totalCount = page.totalCount ?? page.items.length
          boardColumns[cat].error = null
          merged = mergeUniqueTasks(merged, page.items)
        }
        tasks.value = merged
        cache.markRevalidated(revalidateKey)
        void cache.writeCachedTaskList(queryKey, merged)
        return
      }

      // 列表模式：Deferred Join 真·页码分页（每页仅渲染当页 pageSize 条）
      const requestedPage = Math.max(1, Math.floor(listPage.value || 1))
      const page = await api.listTasksPage({
        ...baseParams,
        category: quickCat,
        page: requestedPage,
        limit: listPageSize.value,
        includeTotal: true
      })

      if (seq !== requestSeq) return

      resetBoardPagination()
      const total = page.totalCount ?? page.items.length
      const totalPages = page.totalPages ?? (total === 0 ? 0 : Math.ceil(total / listPageSize.value))

      // 若当前页超出最新总页数（如删空末页），自动回退到最后一有效页重新拉取
      if (totalPages > 0 && requestedPage > totalPages) {
        listPage.value = totalPages
        listTotalCount.value = total
        listTotalPages.value = totalPages
        void loadWorkspaceData({ force: true })
        return
      }

      tasks.value = page.items
      listTotalCount.value = total
      listTotalPages.value = totalPages
      cache.markRevalidated(revalidateKey)
      void cache.writeCachedTaskList(queryKey, page.items)
    } catch (err) {
      if (seq !== requestSeq) return
      if (hasCached && err instanceof Error && err.name === 'AuthTransientError') {
        return
      }
      const msg = err instanceof Error ? err.message : '加载任务失败'
      if (ws.appliedJql.value.trim()) {
        jqlError.value = msg
      } else if (!hasCached) {
        toast.add({ title: '加载失败', description: msg, color: 'error' })
      }
    } finally {
      if (seq === requestSeq) {
        loading.value = false
      }
    }
  }

  function goToListPage(nextPage: number) {
    const target = clampPageNumber(nextPage, listTotalPages.value || nextPage)
    if (target === listPage.value) return
    listPage.value = target
    scrollMainPanelToTop()
    void loadWorkspaceData()
  }

  function setListPageSize(size: ListPageSize) {
    const normalized = normalizeListPageSize(size)
    if (normalized === listPageSize.value) return
    listPageSize.value = normalized
    listPage.value = 1
    scrollMainPanelToTop()
    void loadWorkspaceData({ force: true })
  }

  async function loadMoreBoardColumn(category: StateCategory) {
    const col = boardColumns[category]
    if (col.loadingMore || loading.value || !col.hasMore || !col.nextCursor) return
    if (isOfflineNow()) {
      col.error = '需联网加载更多'
      return
    }

    const seq = requestSeq
    const queryKey = currentQueryCacheKey()
    col.loadingMore = true
    col.error = null

    try {
      const page = await api.listTasksPage({
        ...buildBaseTaskQueryParams(),
        category,
        limit: category === 'Closed' ? BOARD_CLOSED_COLUMN_PAGE_SIZE : BOARD_ACTIVE_COLUMN_PAGE_SIZE,
        cursor: col.nextCursor,
        includeTotal: false
      })
      if (seq !== requestSeq) return

      const nextTasks = mergeUniqueTasks(tasks.value, page.items)
      tasks.value = nextTasks
      col.nextCursor = page.nextCursor ?? null
      col.hasMore = page.hasMore
      void cache.writeCachedTaskList(queryKey, nextTasks)
    } catch (err) {
      if (seq !== requestSeq) return
      col.error = err instanceof Error ? err.message : '加载失败，请重试'
    } finally {
      if (seq === requestSeq) {
        col.loadingMore = false
      }
    }
  }

  function prependOfflineTask(localTask: TaskItem) {
    tasks.value = [localTask, ...tasks.value.filter(t => t.id !== localTask.id)]
  }

  async function handleToggleComplete(task: TaskItem) {
    const targetCategory: StateCategory = task.stateCategory === 'Closed' ? 'Open' : 'Closed'
    const proj = ws.meta.value.projects.find(p => p.id === task.projectId)
    const fullWorkflow = resolveFullWorkflowForProject(
      proj?.effectiveWorkflowId ?? proj?.effectiveWorkflow.id,
      ws.meta.value.workflows
    )
    let explicitStateId: string | undefined
    if (fullWorkflow?.strictTransitions) {
      const allowedNext = getAllowedTargetStates(fullWorkflow, task.stateId)
        .filter(s => s.id !== task.stateId && s.category === targetCategory)
      if (allowedNext.length === 0) {
        toast.add({
          title: '严格流转模式已拦截',
          description: formatStrictTransitionHint(fullWorkflow, task.stateId, targetCategory === 'Closed' ? '已结束' : '待处理'),
          color: 'warning'
        })
        return
      }
      explicitStateId = allowedNext[0]!.id
    }
    const optimisticApply = () => {
      tasks.value = tasks.value.map(t => (t.id === task.id ? { ...t, stateCategory: targetCategory, ...(explicitStateId ? { stateId: explicitStateId } : {}) } : t))
    }
    try {
      if (isOfflineNow() || task.id.startsWith('local-')) {
        optimisticApply()
        await sync.enqueueUpdateTask(
          explicitStateId ? { taskId: task.id, stateId: explicitStateId } : { taskId: task.id, targetCategory },
          `${task.displayKey} ${task.title}`
        )
        toast.add({ title: '已暂存状态修改，联网后同步', color: 'warning' })
        return
      }
      await api.updateTask(task.id, explicitStateId ? { stateId: explicitStateId } : { targetCategory })
      await loadWorkspaceData({ force: true })
      await ws.refreshMetadata({ force: true })
    } catch (err) {
      if (isTransientOfflineError(err)) {
        optimisticApply()
        await sync.enqueueUpdateTask({ taskId: task.id, targetCategory }, `${task.displayKey} ${task.title}`)
        toast.add({ title: '已暂存状态修改，联网后同步', color: 'warning' })
        return
      }
      toast.add({
        title: '状态更新失败',
        description: err instanceof Error ? err.message : '未知错误',
        color: 'error'
      })
    }
  }

  async function handleMoveTask(
    task: TaskItem,
    target: { category?: StateCategory; stateId?: string; priority?: TaskPriority }
  ) {
    const optimisticApply = () => {
      tasks.value = tasks.value.map(t => (
        t.id === task.id
          ? {
              ...t,
              stateCategory: target.category ?? t.stateCategory,
              stateId: target.stateId ?? t.stateId,
              priority: target.priority ?? t.priority
            }
          : t
      ))
    }
    try {
      if (isOfflineNow() || task.id.startsWith('local-')) {
        optimisticApply()
        await sync.enqueueUpdateTask({
          taskId: task.id,
          targetCategory: target.category,
          stateId: target.stateId,
          priority: target.priority
        }, `${task.displayKey} ${task.title}`)
        toast.add({ title: '已暂存变更，联网后同步', color: 'warning' })
        return
      }
      await api.updateTask(task.id, {
        targetCategory: target.category,
        stateId: target.stateId,
        priority: target.priority
      })
      await loadWorkspaceData({ force: true })
      await ws.refreshMetadata({ force: true })
    } catch (err) {
      if (isTransientOfflineError(err)) {
        optimisticApply()
        await sync.enqueueUpdateTask({
          taskId: task.id,
          targetCategory: target.category,
          stateId: target.stateId,
          priority: target.priority
        }, `${task.displayKey} ${task.title}`)
        toast.add({ title: '已暂存变更，联网后同步', color: 'warning' })
        return
      }
      toast.add({
        title: '移动失败',
        description: err instanceof Error ? err.message : '未知错误',
        color: 'error'
      })
    }
  }

  // 星图双模式联动：参数变化即时重取；后台刷新走持久化快照队列并温和轮询；离开星图视图回到全览
  const route = useRoute()
  const router = useRouter()

  let starMapPollTimer: ReturnType<typeof setInterval> | null = null
  let starMapPollInFlight = false

  function stopStarMapPolling() {
    if (starMapPollTimer !== null) {
      clearInterval(starMapPollTimer)
      starMapPollTimer = null
    }
  }

  function hasValidStarMapScope(): boolean {
    return ws.isMetaSyncedForActiveWorkspace.value && isScopeValidForWorkspace({
      scopeKind: ws.scopeKind.value, scopeId: ws.scopeId.value, workspaceId: ws.activeWorkspaceId.value,
      projects: ws.meta.value.projects, cycles: ws.meta.value.cycles
    })
  }

  async function pollStarMapSnapshotOnce() {
    if (starMapPollInFlight) return
    if (!hasValidStarMapScope() || !ws.scopeId.value || !shouldPollStarMapSnapshot({
      displayMode: ws.displayMode.value,
      rootTask: starMapView.rootTask.value,
      snapshotStatus: starMap.value.snapshotStatus
    })) {
      stopStarMapPolling()
      return
    }

    const seq = requestSeq
    const starMapKey = buildStarMapCacheKey(
      ws.scopeKind.value,
      ws.scopeId.value,
      starMapIncludeClosed.value,
      starMapView.windowDays.value
    )
    starMapPollInFlight = true
    try {
      const graphData = await api.getStarMap(buildStarMapRequest(
        {
          rootTask: null,
          maxDepth: starMapView.maxDepth.value,
          maxFanout: starMapView.maxFanout.value,
          windowDays: starMapView.windowDays.value,
          includeClosed: starMapIncludeClosed.value
        },
        { kind: ws.scopeKind.value, id: ws.scopeId.value }
      ))
      if (seq !== requestSeq) return
      const normalized = normalizeStarMapGraph(graphData)
      starMap.value = normalized
      if (normalized.snapshotStatus === 'Ready' || normalized.nodes.length > 0) {
        void cache.writeCachedStarMap(starMapKey, normalized)
      }
    } catch {
      // 轮询期间瞬时异常静默跳过，等待下一次轮询
    } finally {
      starMapPollInFlight = false
    }
  }

  function syncStarMapPolling() {
    const needPoll = shouldPollStarMapSnapshot({
      displayMode: ws.displayMode.value,
      rootTask: starMapView.rootTask.value,
      snapshotStatus: starMap.value.snapshotStatus
    })
    if (needPoll && starMapPollTimer === null) {
      starMapPollTimer = setInterval(() => {
        void pollStarMapSnapshotOnce()
      }, STARMAP_SNAPSHOT_POLL_INTERVAL_MS)
    } else if (!needPoll) {
      stopStarMapPolling()
    }
  }

  async function triggerOverviewRefresh() {
    if (ws.displayMode.value !== 'starmap' || starMapView.rootTask.value || !hasValidStarMapScope() || !ws.scopeId.value) return
    if (starMapView.refreshSubmitting.value) return
    starMapView.refreshSubmitting.value = true
    try {
      const statusRes = await api.refreshStarMapOverview(buildStarMapOverviewRefreshRequest(
        {
          rootTask: null,
          maxDepth: starMapView.maxDepth.value,
          maxFanout: starMapView.maxFanout.value,
          windowDays: starMapView.windowDays.value,
          includeClosed: starMapIncludeClosed.value
        },
        { kind: ws.scopeKind.value, id: ws.scopeId.value }
      ))
      starMap.value = applyStarMapSnapshotStatus(starMap.value, statusRes)
      if (statusRes.status === 'Ready') {
        await loadWorkspaceData({ force: true })
      }
    } catch (err) {
      toast.add({
        title: '后台刷新失败',
        description: err instanceof Error ? err.message : '无法提交快照刷新任务',
        color: 'error'
      })
    } finally {
      starMapView.refreshSubmitting.value = false
    }
  }

  function applyStarMapRoute() {
    if (!starMapView.consumeRoute(route.query)) return
    ws.displayMode.value = 'starmap'
    void router.replace({ query: {} })
  }
  applyStarMapRoute()
  onMounted(applyStarMapRoute)

  watch(
    [starMapView.rootTask, starMapView.maxDepth, starMapView.maxFanout, starMapView.windowDays],
    () => {
      if (ws.displayMode.value === 'starmap') void loadWorkspaceData({ force: true })
    }
  )
  watch(starMapView.refreshNonce, () => {
    void triggerOverviewRefresh()
  })
  watch(ws.displayMode, (next) => {
    if (next !== 'starmap' && starMapView.rootTask.value) starMapView.backToOverview()
  })
  watch(
    [() => ws.displayMode.value, () => starMapView.rootTask.value, () => starMap.value.snapshotStatus],
    syncStarMapPolling,
    { immediate: true }
  )
  onBeforeUnmount(stopStarMapPolling)

  return {
    tasks,
    starMap,
    scopedStarMap,
    starMapIncludeClosed,
    starMapExceedsLimit,
    forceRenderLargeGraph,
    loading,
    jqlError,
    listPage,
    listPageSize,
    listTotalCount,
    listTotalPages,
    boardColumnPagination,
    headerCountText,
    clearFeedState,
    loadWorkspaceData,
    goToListPage,
    setListPageSize,
    hydrateListPagination,
    resetListPage,
    loadMoreBoardColumn,
    prependOfflineTask,
    handleToggleComplete,
    handleMoveTask
  }
}
