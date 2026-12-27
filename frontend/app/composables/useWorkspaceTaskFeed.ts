import type { BoardColumnPaginationState } from '~/components/TaskBoardView.vue'
import type { ListTasksParams } from '~/composables/useAtlasApi'
import { buildStarMapCacheKey, buildTaskQueryCacheKey } from '~/composables/useAtlasCache'
import { isOfflineNow } from '~/composables/useOfflineSync'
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

export const LIST_PAGE_SIZE = 50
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
  const starMapIncludeClosed = ref(false)
  const forceRenderLargeGraph = ref(false)
  const loading = ref(false)
  const jqlError = ref<string | null>(null)

  const listNextCursor = ref<string | null>(null)
  const listHasMore = ref(false)
  const listTotalCount = ref<number | null>(null)
  const loadingMore = ref(false)
  const loadMoreError = ref<string | null>(null)

  const boardColumns = reactive<Record<StateCategory, BoardColumnCursorState>>({
    Open: createEmptyBoardColumnState(),
    Active: createEmptyBoardColumnState(),
    Closed: createEmptyBoardColumnState()
  })

  // 星图子集裁剪：当叠加了 View / Ready / JQL / 搜索词时，仅展示当前子集的节点与内部边
  const scopedStarMap = computed<StarMapGraph>(() => {
    if (!options.hasActiveFilter.value) {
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
    if (listTotalCount.value !== null && (listHasMore.value || listTotalCount.value > tasks.value.length)) {
      return `${tasks.value.length}/${listTotalCount.value} 条`
    }
    return `${listTotalCount.value ?? tasks.value.length} 条`
  })

  let requestSeq = 0

  function resetListPagination() {
    listNextCursor.value = null
    listHasMore.value = false
    listTotalCount.value = null
    loadingMore.value = false
    loadMoreError.value = null
  }

  function resetBoardPagination() {
    for (const cat of BOARD_CATEGORIES) {
      Object.assign(boardColumns[cat], createEmptyBoardColumnState())
    }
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

    if (ws.appliedJql.value.trim()) {
      params.jql = ws.appliedJql.value.trim()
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
    return buildTaskQueryCacheKey({
      scopeKind: ws.scopeKind.value,
      scopeId: ws.scopeId.value ?? '',
      quickFilter: ws.quickFilter.value,
      readyOnly: ws.readyOnly.value,
      appliedJql: ws.appliedJql.value,
      searchText: options.searchText.value,
      displayMode: ws.displayMode.value === 'board' ? 'board' : 'list',
      sortField: ws.sortField.value,
      sortDir: ws.sortDir.value
    })
  }

  async function loadWorkspaceData(opts?: { force?: boolean }) {
    if (!ws.scopeId.value) {
      tasks.value = []
      starMap.value = createEmptyStarMapGraph()
      resetListPagination()
      resetBoardPagination()
      return
    }

    const seq = ++requestSeq
    const mode = ws.displayMode.value
    const wantStarMap = mode === 'starmap'
    const wantBoard = mode === 'board'
    const queryKey = currentQueryCacheKey()
    const starMapKey = buildStarMapCacheKey(ws.scopeKind.value, ws.scopeId.value, starMapIncludeClosed.value)

    // 先水合内存热缓存或 IndexedDB，实现切页 0ms 秒开
    let hasCached = false
    if (!wantStarMap || options.hasActiveFilter.value) {
      const syncTasks = cache.getCachedTaskListSync(queryKey)
      if (syncTasks) {
        tasks.value = syncTasks
        hasCached = true
      } else {
        const storedTasks = await cache.readCachedTaskList(queryKey)
        if (seq !== requestSeq) return
        if (storedTasks) {
          tasks.value = storedTasks
          hasCached = true
        }
      }
    }

    if (wantStarMap) {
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
    loadMoreError.value = null

    const revalidateKey = `query:${queryKey}:${wantStarMap ? `map:${starMapIncludeClosed.value}` : mode}`
    if (!opts?.force && hasCached && !cache.shouldRevalidate(revalidateKey)) {
      loading.value = false
      return
    }

    try {
      const baseParams = buildBaseTaskQueryParams()
      const quickCat = resolveQuickFilterCategory()

      if (wantStarMap) {
        const [graphData, filteredPage] = await Promise.all([
          api.getStarMap({
            ...(ws.scopeKind.value === 'project'
              ? { projectId: ws.scopeId.value }
              : { cycleId: ws.scopeId.value }),
            includeClosed: starMapIncludeClosed.value
          }),
          options.hasActiveFilter.value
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
        void cache.writeCachedStarMap(starMapKey, normalizedGraph)
        if (filteredPage) {
          tasks.value = filteredPage.items
          listNextCursor.value = filteredPage.nextCursor ?? null
          listHasMore.value = filteredPage.hasMore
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

      // 列表模式：Keyset 游标分页首屏
      const page = await api.listTasksPage({
        ...baseParams,
        category: quickCat,
        limit: LIST_PAGE_SIZE,
        includeTotal: true
      })

      if (seq !== requestSeq) return

      resetBoardPagination()
      tasks.value = page.items
      listNextCursor.value = page.nextCursor ?? null
      listHasMore.value = page.hasMore
      listTotalCount.value = page.totalCount ?? page.items.length
      loadMoreError.value = null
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

  async function loadMoreListTasks() {
    if (loadingMore.value || loading.value || !listHasMore.value || !listNextCursor.value) return
    if (isOfflineNow()) {
      loadMoreError.value = '离线状态下无法加载更多任务'
      return
    }

    const seq = requestSeq
    const queryKey = currentQueryCacheKey()
    loadingMore.value = true
    loadMoreError.value = null

    try {
      const page = await api.listTasksPage({
        ...buildBaseTaskQueryParams(),
        category: resolveQuickFilterCategory(),
        limit: LIST_PAGE_SIZE,
        cursor: listNextCursor.value,
        includeTotal: false
      })
      if (seq !== requestSeq) return

      const nextTasks = mergeUniqueTasks(tasks.value, page.items)
      tasks.value = nextTasks
      listNextCursor.value = page.nextCursor ?? null
      listHasMore.value = page.hasMore
      void cache.writeCachedTaskList(queryKey, nextTasks)
    } catch (err) {
      if (seq !== requestSeq) return
      loadMoreError.value = err instanceof Error ? err.message : '加载更多失败，请重试'
    } finally {
      if (seq === requestSeq) {
        loadingMore.value = false
      }
    }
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

  return {
    tasks,
    starMap,
    scopedStarMap,
    starMapIncludeClosed,
    starMapExceedsLimit,
    forceRenderLargeGraph,
    loading,
    jqlError,
    listHasMore,
    listTotalCount,
    loadingMore,
    loadMoreError,
    boardColumnPagination,
    headerCountText,
    loadWorkspaceData,
    loadMoreListTasks,
    loadMoreBoardColumn,
    prependOfflineTask,
    handleToggleComplete,
    handleMoveTask
  }
}
