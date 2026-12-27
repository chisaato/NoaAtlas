<script setup lang="ts">
import type { BoardColumnPaginationState, ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import {
  CATEGORY_META,
  PRIORITY_META,
  createEmptyStarMapGraph,
  getTaskRouteKey,
  normalizeStarMapGraph,
  normalizeTaskRouteParam,
  type ProjectVisibility,
  type SavedViewItem,
  type StarMapGraph,
  type StateCategory,
  type TaskItem,
  type TaskPriority,
  type WorkspaceItem
} from '~/types/atlas'
import type { ListTasksParams } from '~/composables/useAtlasApi'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'
import {
  DEFAULT_TASK_SORT,
  mapSortFieldToServer,
  sortTasks,
  type TaskSortField
} from '~/utils/taskSorting'
import { groupTasksByAxis } from '~/utils/taskGrouping'
import { handleAuthPageError } from '~/utils/authError'
import { buildStarMapCacheKey, buildTaskQueryCacheKey } from '~/composables/useAtlasCache'
import { isOfflineNow } from '~/composables/useOfflineSync'
import { isTransientOfflineError } from '~/utils/offlineOutbox'
import {
  readIndexSessionState,
  readScrollPosition,
  writeIndexSessionState,
  writeScrollPosition
} from '~/utils/pagePersistence'

const LIST_PAGE_SIZE = 50
const BOARD_ACTIVE_COLUMN_PAGE_SIZE = 50
const BOARD_CLOSED_COLUMN_PAGE_SIZE = 30
const STARMAP_SAFE_NODE_LIMIT = 150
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

const route = useRoute()
const router = useRouter()
const toast = useToast()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const cache = useAtlasCache()
const sync = useOfflineSync()
const { openComposer } = useTaskComposer()

function openCreateTask() {
  openComposer({
    modalOpen: createTaskOpen,
    projectId: ws.activeProject.value?.id,
    cycleId: ws.activeCycle.value?.id
  })
}

// --- 任务与星图数据 ---
const tasks = ref<TaskItem[]>([])
const starMap = ref<StarMapGraph>(createEmptyStarMapGraph())
const starMapIncludeClosed = ref(false)
const loading = ref(false)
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
const searchText = ref('')
const mobileSidebarOpen = ref(false)
const mobileSearchOpen = ref(false)
const mobileSearchInputRef = ref<{ inputRef?: HTMLInputElement | null } | null>(null)
const showJqlEditor = ref(false)
const jqlInput = ref('')
const jqlError = ref<string | null>(null)
const forceRenderLargeGraph = ref(false)

// --- 弹窗状态 ---
const createTaskOpen = ref(false)
const createTaskSubmitting = ref(false)

const createViewOpen = ref(false)
const createViewSubmitting = ref(false)
const createViewError = ref<string | null>(null)

const cycleModalOpen = ref(false)
const cycleSubmitting = ref(false)
const cycleTasksModalOpen = ref(false)

const projectModalOpen = ref(false)
const projectSubmitting = ref(false)

const workspaceModalOpen = ref(false)

// --- 当前标题与派生状态 ---
const currentHeading = computed(() => {
  if (ws.scopeKind.value === 'cycle' && ws.activeCycle.value) {
    return ws.activeCycle.value.name
  }
  if (ws.scopeKind.value === 'project' && ws.activeProject.value) {
    return ws.activeProject.value.name
  }
  return '工作台'
})

useHead({
  title: () => `${currentHeading.value} · Noa.Atlas`
})

const hasExplicitScope = computed(() => Boolean(ws.scopeId.value))

const hasActiveFilter = computed(() =>
  Boolean(
    ws.activeView.value
    || ws.appliedJql.value.trim()
    || ws.quickFilter.value !== 'all'
    || ws.readyOnly.value
    || searchText.value.trim()
  )
)

const isCrossProjectWorkflowFallback = computed(() =>
  ws.columnAxis.value === 'state' && !ws.activeProject.value
)

const effectiveColumnAxis = computed<ColumnAxis>(() =>
  isCrossProjectWorkflowFallback.value ? 'category' : ws.columnAxis.value
)

const cycleProgress = computed(() => {
  const c = ws.activeCycle.value
  if (!c || c.taskCount === 0) return 0
  return Math.round((c.closedCount / c.taskCount) * 100)
})

const isDefaultSort = computed(() =>
  ws.sortField.value === DEFAULT_TASK_SORT.field && ws.sortDir.value === DEFAULT_TASK_SORT.dir
)

const listDisplayModified = computed(() =>
  ws.groupBy.value !== 'none' || ws.compactDensity.value || !isDefaultSort.value
)

const boardDisplayModified = computed(() =>
  ws.groupBy.value !== 'none' || ws.columnAxis.value !== 'category' || !isDefaultSort.value
)

const sortedTasks = computed(() =>
  sortTasks(tasks.value, ws.sortField.value, ws.sortDir.value)
)

function resetListDisplay() {
  ws.groupBy.value = 'none'
  ws.compactDensity.value = false
  ws.setTaskSort(DEFAULT_TASK_SORT.field, DEFAULT_TASK_SORT.dir)
}

function resetBoardDisplay() {
  ws.groupBy.value = 'none'
  ws.columnAxis.value = 'category'
  ws.setTaskSort(DEFAULT_TASK_SORT.field, DEFAULT_TASK_SORT.dir)
}

function handleSortFieldChange(value: TaskSortField) {
  ws.setTaskSort(value)
}

// 列表分组结果（与看板行泳道共享同一份 groupBy 状态，切换模式不丢失）
const groupedList = computed(() =>
  groupTasksByAxis(sortedTasks.value, ws.groupBy.value, '')
)

// 星图子集裁剪：当叠加了 View / Ready / JQL / 搜索词时，仅展示当前子集的节点与内部边
const scopedStarMap = computed<StarMapGraph>(() => {
  if (!hasActiveFilter.value) {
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
    if (!hasActiveFilter.value && total > shown) {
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

// --- 数据加载（范围 × 过滤正交查询，绝不发无范围星图全表请求） ---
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
    q: searchText.value.trim() || undefined,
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
    searchText: searchText.value,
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
  if (!wantStarMap || hasActiveFilter.value) {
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
        hasActiveFilter.value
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
    // 网络暂态异常或离线时保留已水合的本地缓存，不弹打扰错误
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

const sessionStateHydrated = ref(false)
let indexScrollEl: HTMLElement | null = null

function hydrateIndexSessionState() {
  if (sessionStateHydrated.value) return
  const ns = cache.resolveNamespace()
  if (!ns) return
  sessionStateHydrated.value = true
  const saved = readIndexSessionState(ns.userId, ns.workspaceId)
  if (!saved) return
  searchText.value = saved.searchText
  mobileSearchOpen.value = saved.mobileSearchOpen
  showJqlEditor.value = saved.showJqlEditor
  if (saved.jqlInput) {
    jqlInput.value = saved.jqlInput
  }
}

watch(
  [searchText, mobileSearchOpen, showJqlEditor, jqlInput],
  () => {
    const ns = cache.resolveNamespace()
    if (!ns || !sessionStateHydrated.value) return
    writeIndexSessionState(ns.userId, ns.workspaceId, {
      searchText: searchText.value,
      mobileSearchOpen: mobileSearchOpen.value,
      showJqlEditor: showJqlEditor.value,
      jqlInput: jqlInput.value
    })
  }
)

function resolveIndexScrollEl(): HTMLElement | null {
  return document.querySelector<HTMLElement>('#atlas-main-panel [data-slot="body"]')
}

function resolveBoardHorizontalScrollEl(): HTMLElement | null {
  return document.querySelector<HTMLElement>('#atlas-main-panel [data-atlas-board-scroll]')
}

function captureIndexScroll() {
  const ns = cache.resolveNamespace()
  const el = indexScrollEl ?? resolveIndexScrollEl()
  if (!ns || !el) return
  const boardEl = ws.displayMode.value === 'board' ? resolveBoardHorizontalScrollEl() : null
  writeScrollPosition(ns.userId, ns.workspaceId, `index:${ws.displayMode.value}`, {
    top: el.scrollTop,
    left: boardEl ? boardEl.scrollLeft : el.scrollLeft
  })
}

function restoreIndexScroll() {
  const ns = cache.resolveNamespace()
  if (!ns) return
  const pos = readScrollPosition(ns.userId, ns.workspaceId, `index:${ws.displayMode.value}`)
  if (!pos) return
  void nextTick(() => {
    const el = indexScrollEl ?? resolveIndexScrollEl()
    if (el) {
      el.scrollTop = pos.top
      if (ws.displayMode.value !== 'board') {
        el.scrollLeft = pos.left
      }
    }
    if (ws.displayMode.value === 'board') {
      const boardEl = resolveBoardHorizontalScrollEl()
      if (boardEl) {
        boardEl.scrollLeft = pos.left
      }
    }
  })
}

async function refreshAll(opts?: { force?: boolean }) {
  try {
    await ws.hydrateCachedMetadata()
    hydrateIndexSessionState()
    if (ws.meta.value.loaded && ws.scopeId.value) {
      if (!jqlInput.value) jqlInput.value = ws.appliedJql.value
      void loadWorkspaceData(opts).then(() => restoreIndexScroll())
    }
    await ws.refreshMetadata(opts)
    hydrateIndexSessionState()
    if (!showJqlEditor.value) {
      jqlInput.value = ws.appliedJql.value
    }
    await loadWorkspaceData(opts)
    restoreIndexScroll()
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    if (!ws.meta.value.loaded) {
      toast.add({
        title: '初始化失败',
        description: err instanceof Error ? err.message : '无法连接后端服务',
        color: 'error'
      })
    }
  }
}

function toggleMobileSearch() {
  mobileSearchOpen.value = !mobileSearchOpen.value
  if (mobileSearchOpen.value) {
    void nextTick(() => {
      mobileSearchInputRef.value?.inputRef?.focus()
    })
  }
}

function hasCaptureShortcutQuery() {
  const raw = route.query.capture
  return Array.isArray(raw) ? raw.includes('1') : raw === '1'
}

// PWA Shortcut（/?capture=1）：清理 query 参数并直接打开新建任务
async function consumeCaptureShortcut() {
  if (!hasCaptureShortcutQuery()) return
  const nextQuery = { ...route.query }
  delete nextQuery.capture
  await router.replace({ query: nextQuery })
  openCreateTask()
}

watch(
  [() => ws.meta.value.loaded, () => route.query.capture],
  ([loaded]) => {
    if (!loaded) return
    void consumeCaptureShortcut()
  },
  { immediate: true }
)

const anyOverlayOpen = computed(() =>
  mobileSidebarOpen.value
  || createTaskOpen.value
  || createViewOpen.value
  || cycleModalOpen.value
  || cycleTasksModalOpen.value
  || projectModalOpen.value
  || workspaceModalOpen.value
)

function handleGlobalKeydown(e: KeyboardEvent) {
  if (e.defaultPrevented || e.isComposing || e.keyCode === 229) return
  if (e.metaKey || e.ctrlKey || e.altKey || e.shiftKey) return
  if (e.key !== 'c' && e.key !== 'C') return
  if (anyOverlayOpen.value || !hasExplicitScope.value) return
  if (document.querySelector('[role="menu"][data-state="open"]')) return

  const target = e.target as HTMLElement | null
  if (target) {
    const tag = target.tagName
    if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || target.isContentEditable) {
      return
    }
    if (target.closest('[contenteditable="true"], [role="dialog"], [role="listbox"], [role="menu"]')) {
      return
    }
  }

  e.preventDefault()
  openCreateTask()
}

function handleBackgroundRevalidate() {
  if (document.visibilityState === 'hidden') return
  if (!navigator.onLine) return
  void refreshAll()
}

onMounted(() => {
  indexScrollEl = resolveIndexScrollEl()
  window.addEventListener('keydown', handleGlobalKeydown)
  window.addEventListener('online', handleBackgroundRevalidate)
  document.addEventListener('visibilitychange', handleBackgroundRevalidate)
  void refreshAll()
})

// 任意范围/过滤/展示/排序切换时刷新数据，并重置大图放行标记
watch(
  [ws.scopeKind, ws.scopeId, ws.quickFilter, ws.readyOnly, ws.appliedJql, ws.displayMode, ws.sortField, ws.sortDir],
  () => {
    forceRenderLargeGraph.value = false
    void loadWorkspaceData()
  }
)

watch(starMapIncludeClosed, () => {
  if (ws.displayMode.value === 'starmap') {
    forceRenderLargeGraph.value = false
    void loadWorkspaceData({ force: true })
  }
})

watch(
  () => ws.appliedJql.value,
  (val) => {
    jqlInput.value = val
  }
)

let searchTimer: ReturnType<typeof setTimeout> | null = null
watch(searchText, () => {
  if (searchTimer) clearTimeout(searchTimer)
  searchTimer = setTimeout(() => {
    void loadWorkspaceData()
  }, 220)
})

onBeforeUnmount(() => {
  captureIndexScroll()
})

onUnmounted(() => {
  window.removeEventListener('keydown', handleGlobalKeydown)
  window.removeEventListener('online', handleBackgroundRevalidate)
  document.removeEventListener('visibilitychange', handleBackgroundRevalidate)
  if (searchTimer) clearTimeout(searchTimer)
})

// --- 导航与过滤交互 ---
function handleSelectScope(kind: ScopeKind, id: string) {
  ws.selectScope(kind, id, { resetDisplayToList: true })
}

function handleOpenIssues() {
  ws.displayMode.value = 'list'
}

function handleToggleView(view: SavedViewItem) {
  ws.toggleViewFilter(view)
  jqlError.value = null
}

function formatJqlError(check: { error?: string; line?: number; column?: number }): string {
  const base = check.error || 'JQL 语法有误'
  return typeof check.line === 'number' && typeof check.column === 'number'
    ? `${base}（第 ${check.line} 行，第 ${check.column} 列）`
    : base
}

async function applyCustomJql() {
  const q = jqlInput.value.trim()
  if (!q) {
    ws.activeViewId.value = undefined
    ws.appliedJql.value = ''
    jqlError.value = null
    return
  }

  if (isOfflineNow()) {
    jqlError.value = '需联网操作：离线状态下无法校验自定义 JQL'
    sync.notifyOnlineRequired('JQL 语法校验')
    return
  }

  try {
    const check = await api.validateJql(q)
    if (!check.valid) {
      jqlError.value = formatJqlError(check)
      return
    }
    jqlError.value = null
    ws.activeViewId.value = undefined
    ws.quickFilter.value = 'all'
    if (ws.appliedJql.value === q) {
      void loadWorkspaceData()
      return
    }
    ws.appliedJql.value = q
  } catch (err) {
    jqlError.value = err instanceof Error ? err.message : 'JQL 校验失败'
  }
}

function openTaskPage(taskOrKey: TaskItem | string) {
  const key = typeof taskOrKey === 'string'
    ? normalizeTaskRouteParam(taskOrKey)
    : getTaskRouteKey(taskOrKey)
  void router.push(`/tasks/${encodeURIComponent(key)}`)
}

// --- 任务创建 / 状态流转 ---
async function handleCreateTask(
  payload: {
    title: string
    projectId?: string
    priority: TaskPriority
    cycleId?: string
    emoji?: string
    descriptionMd?: string
    labelIds?: string[]
    continuousAdd: boolean
  },
  done: (ok: boolean) => void
) {
  createTaskSubmitting.value = true
  const targetProject = ws.meta.value.projects.find(p => p.id === payload.projectId)
  const queueCreate = async () => {
    const localTask = await sync.enqueueCreateTask({
      title: payload.title,
      projectId: payload.projectId,
      priority: payload.priority,
      cycleId: payload.cycleId,
      emoji: payload.emoji,
      descriptionMd: payload.descriptionMd,
      labelIds: payload.labelIds
    }, targetProject)
    done(true)
    tasks.value = [localTask as unknown as TaskItem, ...tasks.value.filter(t => t.id !== localTask.id)]
    if (payload.continuousAdd) {
      toast.add({
        title: '已加入待同步队列',
        description: `${localTask.title}（恢复联网后自动同步）`,
        color: 'warning'
      })
      return
    }
    createTaskOpen.value = false
    toast.add({
      title: '已离线暂存任务',
      description: '恢复网络后将自动创建并替换编号',
      color: 'warning'
    })
    openTaskPage(localTask.id)
  }

  try {
    if (isOfflineNow()) {
      await queueCreate()
      return
    }
    const created = await api.createTask({
      title: payload.title,
      projectId: payload.projectId,
      priority: payload.priority,
      cycleId: payload.cycleId,
      emoji: payload.emoji,
      descriptionMd: payload.descriptionMd,
      labelIds: payload.labelIds
    })
    done(true)
    const targetKey = getTaskRouteKey(created)
    if (payload.continuousAdd) {
      toast.add({
        title: `已创建 ${created.displayKey}`,
        description: created.title,
        color: 'success',
        actions: [{
          label: '打开',
          onClick: () => openTaskPage(targetKey)
        }]
      })
      await refreshAll({ force: true })
      return
    }
    createTaskOpen.value = false
    toast.add({
      title: `已创建 ${created.displayKey}`,
      description: created.title,
      color: 'success'
    })
    await refreshAll({ force: true })
    openTaskPage(targetKey)
  } catch (err) {
    if (isTransientOfflineError(err)) {
      await queueCreate()
      return
    }
    done(false)
    toast.add({
      title: '创建任务失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    createTaskSubmitting.value = false
  }
}

async function handleToggleComplete(task: TaskItem) {
  const targetCategory: StateCategory = task.stateCategory === 'Closed' ? 'Open' : 'Closed'
  const optimisticApply = () => {
    tasks.value = tasks.value.map(t => (t.id === task.id ? { ...t, stateCategory: targetCategory } : t))
  }
  try {
    if (isOfflineNow() || task.id.startsWith('local-')) {
      optimisticApply()
      await sync.enqueueUpdateTask({ taskId: task.id, targetCategory }, `${task.displayKey} ${task.title}`)
      toast.add({ title: '已暂存状态修改，联网后同步', color: 'warning' })
      return
    }
    await api.updateTask(task.id, { targetCategory })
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

// --- View / Cycle / Project 管理 ---
function openCreateViewModal() {
  createViewError.value = null
  createViewOpen.value = true
}

async function handleCreateView(payload: { name: string; jql: string }) {
  createViewSubmitting.value = true
  createViewError.value = null
  try {
    if (payload.jql) {
      const check = await api.validateJql(payload.jql)
      if (!check.valid) {
        createViewError.value = formatJqlError(check)
        return
      }
    }
    const created = await api.createView({
      name: payload.name,
      jql: payload.jql,
      displayType: 'List',
      columnAxis: 'category',
      swimlaneAxis: 'none',
      isPinned: true
    })
    createViewOpen.value = false
    await ws.refreshMetadata()
    ws.activateView(created)
    toast.add({ title: `已保存视图「${created.name}」`, color: 'success' })
  } catch (err) {
    createViewError.value = err instanceof Error ? err.message : '保存视图失败'
  } finally {
    createViewSubmitting.value = false
  }
}

async function handleDeleteView(view: SavedViewItem) {
  try {
    await api.deleteView(view.id)
    await ws.refreshMetadata()
    toast.add({ title: '已删除视图', description: view.name, color: 'neutral' })
  } catch (err) {
    toast.add({
      title: '删除视图失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

async function handleCreateCycle(payload: { name: string; goal?: string; isActive: boolean }) {
  cycleSubmitting.value = true
  try {
    const created = await api.createCycle(payload)
    cycleModalOpen.value = false
    toast.add({ title: `已创建 Cycle：${created.name}`, color: 'success' })
    await ws.refreshMetadata()
    ws.selectScope('cycle', created.id, { resetDisplayToList: true })
  } catch (err) {
    toast.add({
      title: '创建 Cycle 失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    cycleSubmitting.value = false
  }
}

function openCreateProject() {
  projectModalOpen.value = true
}

async function handleCreateProject(payload: {
  name: string
  keyPrefix?: string | null
  description?: string | null
  parentId?: string | null
  workflowId?: string | null
  isImplicit: boolean
  visibility: ProjectVisibility
}) {
  projectSubmitting.value = true
  try {
    const created = await api.createProject(payload)
    projectModalOpen.value = false
    toast.add({ title: `已创建项目 ${created.name}`, color: 'success' })
    await ws.refreshMetadata()
    ws.selectScope('project', created.id, { resetDisplayToList: true })
  } catch (err) {
    toast.add({
      title: '创建项目失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    projectSubmitting.value = false
  }
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  ws.clearFilter()
  ws.scopeId.value = undefined
  await refreshAll()
}

function openCreateWorkspace() {
  workspaceModalOpen.value = true
}

async function handleSwitchWorkspace(workspaceId: string) {
  try {
    await ws.switchWorkspace(workspaceId)
    jqlInput.value = ''
    jqlError.value = null
    await loadWorkspaceData()
  } catch (err) {
    toast.add({
      title: '切换工作区失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

async function handleWorkspaceCreated(created: WorkspaceItem) {
  await handleSwitchWorkspace(created.id)
}

const groupByItems: Array<{ label: string; value: SwimlaneAxis }> = [
  { label: '不分组', value: 'none' },
  { label: '按阶段分类', value: 'category' },
  { label: '按项目', value: 'project' },
  { label: '按负责人', value: 'assignee' },
  { label: '按优先级', value: 'priority' }
]

const columnAxisItems: Array<{ label: string; value: ColumnAxis }> = [
  { label: '阶段三态 (Open/Active/Closed)', value: 'category' },
  { label: '工作流状态', value: 'state' },
  { label: '优先级', value: 'priority' }
]
</script>

<template>
  <UDashboardGroup storage-key="noa-atlas-v2" unit="rem">
    <WorkspaceSidebar
      v-model:open="mobileSidebarOpen"
      :me="ws.meta.value.me"
      :workspaces="ws.meta.value.workspaces"
      :active-workspace="ws.activeWorkspace.value"
      :principals="ws.meta.value.principals"
      :formal-projects="ws.formalProjects.value"
      :implicit-projects="ws.implicitProjects.value"
      :cycles="ws.meta.value.cycles"
      :saved-views="ws.meta.value.savedViews"
      :scope-kind="ws.scopeKind.value"
      :scope-id="ws.scopeId.value"
      :active-view-id="ws.activeViewId.value"
      @switch-workspace="handleSwitchWorkspace"
      @create-workspace="openCreateWorkspace"
      @select-scope="handleSelectScope"
      @open-issues="handleOpenIssues"
      @toggle-view="handleToggleView"
      @delete-view="handleDeleteView"
      @open-create-task="openCreateTask"
      @open-create-project="openCreateProject"
      @open-create-cycle="cycleModalOpen = true"
      @open-create-view="openCreateViewModal"
      @switch-principal="handleSwitchPrincipal"
    />

    <UDashboardPanel id="atlas-main-panel">
      <template #header>
        <!-- 第三层：常驻顶栏（搜索 + 三段展示 + 常驻显示设置 + 新建任务 + 刷新，位置永远稳定不跳动） -->
        <div class="pt-safe">
          <UDashboardNavbar
            :title="currentHeading"
            :toggle="false"
            :ui="{ root: 'h-12 px-3 sm:px-4', left: 'min-w-0 flex-1', title: 'min-w-0 truncate text-sm font-semibold' }"
          >
            <template #leading>
              <UDashboardSidebarToggle class="lg:hidden" />
              <UDashboardSidebarCollapse class="hidden lg:flex" />
            </template>

            <template #right>
              <div class="flex items-center gap-1.5 sm:gap-2">
                <!-- 移动端（< sm）：搜索收起为图标按钮，点击在顶栏下方展开紧凑搜索栏 -->
                <UButton
                  size="sm"
                  :color="mobileSearchOpen || searchText.trim() ? 'primary' : 'neutral'"
                  :variant="mobileSearchOpen || searchText.trim() ? 'soft' : 'ghost'"
                  icon="i-lucide-search"
                  aria-label="搜索任务"
                  class="sm:hidden"
                  @click="toggleMobileSearch"
                />

                <UInput
                  v-model="searchText"
                  icon="i-lucide-search"
                  size="sm"
                  placeholder="搜索编号或关键词"
                  class="hidden sm:block w-52"
                />

                <!-- 常驻三段展示切换：列表 | 看板 | 星图 -->
                <div class="hidden md:flex items-center rounded-md border border-default bg-elevated/40 p-0.5">
                  <UButton
                    size="sm"
                    :color="ws.displayMode.value === 'list' ? 'primary' : 'neutral'"
                    :variant="ws.displayMode.value === 'list' ? 'soft' : 'ghost'"
                    icon="i-lucide-list"
                    label="列表"
                    @click="ws.displayMode.value = 'list'"
                  />
                  <UButton
                    size="sm"
                    :color="ws.displayMode.value === 'board' ? 'primary' : 'neutral'"
                    :variant="ws.displayMode.value === 'board' ? 'soft' : 'ghost'"
                    icon="i-lucide-kanban"
                    label="看板"
                    @click="ws.displayMode.value = 'board'"
                  />
                  <UButton
                    size="sm"
                    :color="ws.displayMode.value === 'starmap' ? 'primary' : 'neutral'"
                    :variant="ws.displayMode.value === 'starmap' ? 'soft' : 'ghost'"
                    icon="i-lucide-sparkles"
                    label="星图"
                    @click="ws.displayMode.value = 'starmap'"
                  />
                </div>

                <UButton
                  size="sm"
                  color="primary"
                  icon="i-lucide-plus"
                  aria-label="新建任务 (快捷键 C)"
                  @click="openCreateTask"
                >
                  <span class="hidden sm:inline">新建任务</span>
                  <UKbd value="C" size="sm" class="hidden sm:inline-flex ml-0.5 opacity-85" />
                </UButton>

                <UButton
                  size="sm"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-refresh-cw"
                  :loading="loading"
                  aria-label="刷新任务列表"
                  @click="refreshAll({ force: true })"
                />
              </div>
            </template>
          </UDashboardNavbar>
        </div>

        <!-- 移动端可展开搜索栏（< sm） -->
        <div
          v-if="mobileSearchOpen"
          class="sm:hidden flex items-center gap-1.5 border-b border-default bg-default px-3 py-2"
        >
          <UInput
            ref="mobileSearchInputRef"
            v-model="searchText"
            icon="i-lucide-search"
            size="sm"
            placeholder="搜索编号或关键词"
            :ui="{ base: 'text-base sm:text-sm' }"
            class="min-w-0 flex-1"
          />
          <UButton
            v-if="searchText"
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-x"
            aria-label="清空搜索"
            @click="searchText = ''"
          />
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            label="收起"
            aria-label="收起搜索栏"
            @click="mobileSearchOpen = false"
          />
        </div>

        <!-- 第二层：仿 Linear 快捷状态过滤条（全端统一语义；JQL 与 Ready 收进高级筛选） -->
        <div
          v-if="hasExplicitScope"
          class="flex flex-wrap items-center justify-between gap-2 border-b border-default bg-elevated/25 px-3 py-1.5 sm:px-4 sm:py-2"
        >
          <div class="flex flex-wrap items-center gap-1.5 min-w-0">
            <!-- Cycle 场景保留状态、进度条与管理任务入口 -->
            <template v-if="ws.activeCycle.value">
              <UBadge :color="ws.activeCycle.value.isActive ? 'success' : 'neutral'" variant="subtle" size="sm">
                {{ ws.activeCycle.value.isActive ? '进行中 Cycle' : '规划中 Cycle' }}
              </UBadge>
              <div class="flex items-center gap-1.5 px-1">
                <div class="h-1.5 w-14 sm:w-20 rounded-full bg-elevated overflow-hidden">
                  <div class="h-full bg-primary transition-all" :style="{ width: `${cycleProgress}%` }" />
                </div>
                <span class="font-mono text-xs text-muted tabular-nums">
                  {{ ws.activeCycle.value.closedCount }}/{{ ws.activeCycle.value.taskCount }}
                </span>
              </div>
              <UButton
                size="xs"
                color="neutral"
                variant="outline"
                icon="i-lucide-list-plus"
                label="管理任务"
                @click="cycleTasksModalOpen = true"
              />
              <div class="hidden sm:block h-4 w-px bg-default mx-0.5" />
            </template>

            <!-- 仿 Linear 快捷状态胶囊 -->
            <UButton
              size="xs"
              :color="ws.quickFilter.value === 'active' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'active' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
              label="进行中"
              class="rounded-full px-2.5"
              @click="ws.setQuickFilter('active')"
            />
            <UButton
              size="xs"
              :color="ws.quickFilter.value === 'open' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'open' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
              label="待处理"
              class="rounded-full px-2.5"
              @click="ws.setQuickFilter('open')"
            />
            <UButton
              size="xs"
              :color="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
              label="全部"
              class="rounded-full px-2.5"
              @click="ws.setQuickFilter('all')"
            />
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-layers"
              aria-label="新建视图过滤器"
              title="新建视图过滤器"
              @click="openCreateViewModal"
            />

            <!-- 可推进 Ready 启用芯片 -->
            <UBadge
              v-if="ws.readyOnly.value"
              color="primary"
              variant="soft"
              size="sm"
              class="gap-1"
            >
              <UIcon name="i-lucide-zap" class="size-3" />
              <span>可推进 Ready</span>
              <button
                type="button"
                class="shrink-0 hover:text-default"
                aria-label="取消可推进筛选"
                @click="ws.readyOnly.value = false"
              >
                <UIcon name="i-lucide-x" class="size-3" />
              </button>
            </UBadge>

            <!-- 已套用的 View 过滤器芯片 -->
            <UBadge
              v-if="ws.activeView.value"
              color="primary"
              variant="soft"
              size="sm"
              class="gap-1 max-w-48"
            >
              <span class="truncate">{{ ws.activeView.value.name }}</span>
              <button
                type="button"
                class="shrink-0 hover:text-default"
                aria-label="取消视图过滤"
                @click="ws.clearJqlOrViewFilter()"
              >
                <UIcon name="i-lucide-x" class="size-3" />
              </button>
            </UBadge>

            <UBadge
              v-else-if="ws.appliedJql.value"
              color="primary"
              variant="soft"
              size="sm"
              class="gap-1 font-mono max-w-56"
            >
              <span class="truncate">JQL: {{ ws.appliedJql.value }}</span>
              <button
                type="button"
                class="shrink-0 hover:text-default"
                aria-label="清空 JQL"
                @click="ws.clearJqlOrViewFilter()"
              >
                <UIcon name="i-lucide-x" class="size-3" />
              </button>
            </UBadge>
          </div>

          <div class="flex items-center gap-1.5 sm:gap-2 shrink-0">
            <UButton
              size="xs"
              :color="showJqlEditor || ws.appliedJql.value || ws.readyOnly.value ? 'primary' : 'neutral'"
              :variant="showJqlEditor || ws.appliedJql.value || ws.readyOnly.value ? 'soft' : 'ghost'"
              icon="i-lucide-filter"
              aria-label="高级筛选与 JQL"
              @click="showJqlEditor = !showJqlEditor"
            >
              <span class="hidden sm:inline">筛选 / JQL</span>
            </UButton>
            <UButton
              v-if="ws.appliedJql.value && !ws.activeView.value"
              size="xs"
              color="primary"
              variant="soft"
              icon="i-lucide-bookmark-plus"
              label="存为 View"
              class="hidden sm:inline-flex"
              @click="openCreateViewModal"
            />
            <span class="font-mono text-xs text-muted tabular-nums">
              {{ headerCountText }}
            </span>
          </div>
        </div>

        <!-- 默认折叠的高级筛选 / JQL 面板 -->
        <div
          v-if="hasExplicitScope && showJqlEditor"
          class="border-b border-default bg-default px-3 py-2.5 sm:px-4"
        >
          <form class="flex flex-col gap-2.5 sm:flex-row sm:items-center" @submit.prevent="applyCustomJql">
            <UInput
              v-model="jqlInput"
              icon="i-lucide-terminal"
              size="sm"
              placeholder="JQL 过滤，如: category != Closed AND priority in (Urgent, High)"
              :ui="{ base: 'text-base sm:text-sm font-mono' }"
              class="min-w-0 flex-1 max-w-2xl"
            />
            <div class="flex flex-wrap items-center gap-2 shrink-0">
              <UCheckbox
                v-model="ws.readyOnly.value"
                label="仅看可推进（未被阻塞）"
                size="sm"
              />
              <UButton type="submit" size="xs" color="neutral" variant="soft" label="应用" />
              <UButton
                v-if="ws.appliedJql.value || ws.readyOnly.value"
                size="xs"
                color="neutral"
                variant="ghost"
                label="清空"
                @click="ws.clearFilter()"
              />
              <UButton
                size="xs"
                color="primary"
                variant="ghost"
                icon="i-lucide-bookmark-plus"
                label="存为 View"
                @click="openCreateViewModal"
              />
            </div>
          </form>
        </div>
      </template>

      <template #body>
        <!-- 无任何范围时的直接引导（不渲染无意义的空大局观） -->
        <div v-if="ws.meta.value.loaded && !hasExplicitScope" class="flex flex-col items-center justify-center py-20 text-center space-y-3">
          <UIcon name="i-lucide-folder-plus" class="size-9 text-muted" />
          <div class="text-sm font-medium text-default">尚未选择项目或 Cycle</div>
          <p class="text-xs text-muted max-w-sm">
            先创建一个项目（或个人速记本）来承载任务；需要跨项目推进时，再通过左侧 Cycles 自行挑选任务加入。
          </p>
          <UButton size="sm" color="primary" icon="i-lucide-plus" label="新建项目" @click="openCreateProject" />
        </div>

        <div v-else class="space-y-3 pb-safe-4">
          <UAlert
            v-if="jqlError"
            color="error"
            variant="subtle"
            :title="jqlError"
            icon="i-lucide-alert-circle"
          />

          <!-- 移动端 (< md) 素净列表 + 就近排序控制 -->
          <div class="md:hidden space-y-2.5">
            <div class="flex flex-wrap items-center justify-between gap-2 px-0.5">
              <TaskSortControl
                :model-value="ws.sortField.value"
                :dir="ws.sortDir.value"
                aria-label="任务排序字段"
                @update:model-value="handleSortFieldChange"
                @toggle-dir="ws.toggleTaskSortDir()"
              />
              <UButton
                v-if="!isDefaultSort"
                size="xs"
                color="neutral"
                variant="ghost"
                label="重置"
                @click="ws.setTaskSort(DEFAULT_TASK_SORT.field, DEFAULT_TASK_SORT.dir)"
              />
            </div>

            <TaskListView
              :tasks="sortedTasks"
              :loading="loading"
              :show-project-badge="ws.scopeKind.value === 'cycle'"
              :compact="ws.compactDensity.value"
              :has-more="listHasMore"
              :loading-more="loadingMore"
              :total-count="listTotalCount"
              :loaded-count="tasks.length"
              :load-more-error="loadMoreError"
              :show-pagination-footer="tasks.length > 0"
              @select="openTaskPage"
              @toggle-complete="handleToggleComplete"
              @load-more="loadMoreListTasks"
            />
          </div>

          <!-- 桌面端 (md+) -->
          <div class="hidden md:block">
            <!-- 列表模式：就近提供排序、分组与紧凑密度 -->
            <template v-if="ws.displayMode.value === 'list'">
              <div class="space-y-3">
                <div class="flex flex-wrap items-center justify-between gap-2 px-0.5">
                  <div class="flex flex-wrap items-center gap-2">
                    <TaskSortControl
                      :model-value="ws.sortField.value"
                      :dir="ws.sortDir.value"
                      aria-label="列表排序字段"
                      @update:model-value="handleSortFieldChange"
                      @toggle-dir="ws.toggleTaskSortDir()"
                    />

                    <div class="h-4 w-px bg-default" />

                    <div class="flex items-center gap-1.5">
                      <span class="text-xs text-muted">分组</span>
                      <USelect
                        v-model="ws.groupBy.value"
                        :items="groupByItems"
                        size="xs"
                        class="w-32"
                        aria-label="列表分组维度"
                      />
                    </div>

                    <UButton
                      size="xs"
                      :color="ws.compactDensity.value ? 'primary' : 'neutral'"
                      :variant="ws.compactDensity.value ? 'soft' : 'outline'"
                      icon="i-lucide-rows-3"
                      label="紧凑"
                      @click="ws.compactDensity.value = !ws.compactDensity.value"
                    />
                  </div>

                  <UButton
                    v-if="listDisplayModified"
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    label="重置显示"
                    @click="resetListDisplay"
                  />
                </div>

                <div class="space-y-4">
                  <div v-for="(group, groupIdx) in groupedList" :key="group.key" class="space-y-1.5">
                    <div v-if="group.label" class="flex items-center gap-2 px-1 text-xs font-medium text-muted">
                      <span>{{ group.label }}</span>
                      <span class="font-mono text-xs">{{ group.tasks.length }}</span>
                    </div>
                    <TaskListView
                      :tasks="group.tasks"
                      :loading="loading"
                      :show-project-badge="ws.scopeKind.value === 'cycle'"
                      :compact="ws.compactDensity.value"
                      :has-more="groupIdx === groupedList.length - 1 ? listHasMore : false"
                      :loading-more="groupIdx === groupedList.length - 1 ? loadingMore : false"
                      :total-count="groupIdx === groupedList.length - 1 ? listTotalCount : null"
                      :loaded-count="tasks.length"
                      :load-more-error="groupIdx === groupedList.length - 1 ? loadMoreError : null"
                      :show-pagination-footer="groupIdx === groupedList.length - 1 && tasks.length > 0"
                      @select="openTaskPage"
                      @toggle-complete="handleToggleComplete"
                      @load-more="loadMoreListTasks"
                    />
                  </div>
                </div>
              </div>
            </template>

            <!-- 看板模式：泳道、列轴与列内排序就近下沉至此 -->
            <div v-else-if="ws.displayMode.value === 'board'" class="space-y-3">
              <div class="flex flex-wrap items-center justify-between gap-2 px-0.5">
                <div class="flex flex-wrap items-center gap-2">
                  <div class="flex items-center gap-1.5">
                    <span class="text-xs text-muted">泳道</span>
                    <USelect
                      v-model="ws.groupBy.value"
                      :items="groupByItems"
                      size="xs"
                      class="w-32"
                      aria-label="看板泳道"
                    />
                  </div>

                  <div class="flex items-center gap-1.5">
                    <span class="text-xs text-muted">列轴</span>
                    <USelect
                      v-model="ws.columnAxis.value"
                      :items="columnAxisItems"
                      size="xs"
                      class="w-52"
                      aria-label="看板列轴"
                    />
                  </div>

                  <div class="h-4 w-px bg-default" />

                  <TaskSortControl
                    :model-value="ws.sortField.value"
                    :dir="ws.sortDir.value"
                    aria-label="看板列内排序字段"
                    @update:model-value="handleSortFieldChange"
                    @toggle-dir="ws.toggleTaskSortDir()"
                  />

                  <span v-if="isCrossProjectWorkflowFallback" class="text-xs text-warning">
                    跨项目 Cycle 已按阶段三态对齐
                  </span>
                </div>

                <UButton
                  v-if="boardDisplayModified"
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  label="重置显示"
                  @click="resetBoardDisplay"
                />
              </div>

              <TaskBoardView
                :tasks="sortedTasks"
                :projects="ws.meta.value.projects"
                :active-project="ws.activeProject.value"
                :column-axis="effectiveColumnAxis"
                :swimlane-axis="ws.groupBy.value"
                :column-pagination="boardColumnPagination"
                @select="openTaskPage"
                @move-task="handleMoveTask"
                @toggle-complete="handleToggleComplete"
                @load-more-column="loadMoreBoardColumn"
              />
            </div>

            <!-- 星图模式（强制显式范围 + 过滤子集裁剪 + 大图节点门槛，无多余控件） -->
            <template v-else>
              <div
                v-if="starMapExceedsLimit"
                class="rounded-lg border border-default bg-elevated/30 p-8 text-center space-y-3"
              >
                <UIcon name="i-lucide-sparkles" class="size-7 mx-auto text-warning" />
                <div class="text-sm font-medium text-default">
                  当前范围包含 {{ scopedStarMap.nodes.length }} 个任务节点
                </div>
                <p class="text-xs text-muted max-w-md mx-auto">
                  为保持依赖关系清晰和画布流畅，建议先在上方套用 View、Ready 或 JQL 收窄范围（推荐 ≤ {{ STARMAP_SAFE_NODE_LIMIT }} 节点）。
                </p>
                <div class="flex items-center justify-center gap-2 pt-1">
                  <UButton
                    size="xs"
                    color="primary"
                    variant="soft"
                    icon="i-lucide-filter"
                    label="打开 JQL 收窄范围"
                    @click="showJqlEditor = true"
                  />
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="outline"
                    :label="`仍然渲染全部 ${scopedStarMap.nodes.length} 个节点`"
                    @click="forceRenderLargeGraph = true"
                  />
                </div>
              </div>

              <StarMapCanvas
                v-else
                v-model:include-closed="starMapIncludeClosed"
                :graph="scopedStarMap"
                :loading="loading"
                @select-node="openTaskPage"
                @open-filter="showJqlEditor = true"
              />
            </template>
          </div>
        </div>
      </template>
    </UDashboardPanel>

    <!-- 居中弹窗：新建任务（按需懒加载，避免工作台列表首屏加载编辑器包体） / 新建 View / 新建 Cycle / 管理 Cycle 任务 / 项目设置 -->
    <LazyCreateTaskModal
      v-if="createTaskOpen"
      v-model:open="createTaskOpen"
      :projects="ws.meta.value.projects"
      :cycles="ws.meta.value.cycles"
      :default-project-id="ws.activeProject.value?.id"
      :default-cycle-id="ws.activeCycle.value?.id"
      :submitting="createTaskSubmitting"
      @create="handleCreateTask"
    />

    <CreateViewModal
      v-model:open="createViewOpen"
      :initial-jql="ws.appliedJql.value || jqlInput"
      :submitting="createViewSubmitting"
      :error-message="createViewError"
      @create="handleCreateView"
    />

    <CycleModal
      v-model:open="cycleModalOpen"
      :submitting="cycleSubmitting"
      @create="handleCreateCycle"
    />

    <CycleTasksModal
      v-model:open="cycleTasksModalOpen"
      :cycle="ws.activeCycle.value ?? null"
      :projects="ws.meta.value.projects"
      @changed="refreshAll"
    />

    <ProjectModal
      v-model:open="projectModalOpen"
      :projects="ws.meta.value.projects"
      :workflows="ws.meta.value.workflows"
      :submitting="projectSubmitting"
      @create="handleCreateProject"
    />

    <WorkspaceModal
      v-model:open="workspaceModalOpen"
      @created="handleWorkspaceCreated"
    />
  </UDashboardGroup>
</template>
