<script setup lang="ts">
import type { ColumnAxis } from '~/components/TaskBoardView.vue'
import {
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type SavedViewItem,
  type TaskItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'
import {
  DEFAULT_TASK_SORT,
  sortTasks,
  type TaskSortField
} from '~/utils/taskSorting'
import { groupTasksByAxis } from '~/utils/taskGrouping'
import { handleAuthPageError } from '~/utils/authError'
import { isOfflineNow } from '~/composables/useOfflineSync'
import { formatJqlValidationError } from '~/composables/useWorkspaceMutations'
import { isSameWorkspaceId, isScopeValidForWorkspace } from '~/utils/workspaceScope'
import { getWorkspaceTaskPath } from '~/utils/workspaceRoutes'
import {
  readIndexSessionState,
  readScrollPosition,
  writeIndexSessionState,
  writeScrollPosition
} from '~/utils/pagePersistence'

const route = useRoute()
const router = useRouter()
const toast = useToast()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const cache = useAtlasCache()
const sync = useOfflineSync()
const { openComposer } = useTaskComposer()
const { routeWsId, syncRouteWorkspace } = useRouteWorkspaceSync({
  onError: (err) => {
    if (!ws.meta.value.loaded) {
      toast.add({
        title: '初始化失败',
        description: err instanceof Error ? err.message : '无法连接后端服务',
        color: 'error'
      })
    }
  }
})

// --- 页面交互与筛选输入状态 ---
const searchText = ref('')
const mobileSidebarOpen = ref(false)
const mobileSearchOpen = ref(false)
const showJqlEditor = ref(false)
const jqlInput = ref('')
const cycleTasksModalOpen = ref(false)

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

const isGuestWorkspace = computed(() => ws.activeWorkspace.value?.myRole === 'Guest')
const hasExplicitScope = computed(() => Boolean(ws.scopeId.value))

const hasActiveFilter = computed(() =>
  Boolean(ws.activeView.value || ws.appliedJql.value.trim() || ws.selectedLabelIds.value.length > 0 || ws.quickFilter.value !== 'all' || ws.readyOnly.value || searchText.value.trim())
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

// --- 深模块：三视图分页/缓存数据流 & 跨页共享资源变更 ---
const {
  tasks,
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
} = useWorkspaceTaskFeed({
  searchText,
  hasActiveFilter
})

const {
  createTaskOpen,
  createTaskSubmitting,
  createViewOpen,
  createViewSubmitting,
  createViewError,
  cycleModalOpen,
  cycleSubmitting,
  projectModalOpen,
  projectSubmitting,
  workspaceModalOpen,
  openCreateViewModal,
  openCreateProject,
  openCreateWorkspace,
  handleCreateTask,
  handleCreateView,
  handleDeleteView,
  handleCreateCycle,
  handleCreateProject,
  handleSwitchWorkspace,
  handleWorkspaceCreated
} = useWorkspaceMutations({
  onTaskCreatedOffline: (localTask) => {
    prependOfflineTask(localTask as unknown as TaskItem)
  },
  onTaskCreatedOnline: async (_created, { continuousAdd, stillOnPage }) => { if (continuousAdd && stillOnPage) void loadWorkspaceData({ force: true }).catch(() => {}) },
  onWorkspaceSwitched: async () => {
    jqlInput.value = ''
    jqlError.value = null
    resetListPage()
    await loadWorkspaceData()
  }
})

function openCreateTask() {
  openComposer({
    modalOpen: createTaskOpen,
    projectId: ws.activeProject.value?.id,
    cycleId: ws.activeCycle.value?.id
  })
}

const sortedTasks = computed(() =>
  sortTasks(tasks.value, ws.sortField.value, ws.sortDir.value)
)

const groupedList = computed(() =>
  groupTasksByAxis(sortedTasks.value, ws.groupBy.value, '')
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

// --- 会话级筛选状态与滚动位置记忆 ---
const sessionStateHydrated = ref(false)
let indexScrollEl: HTMLElement | null = null

function hydrateIndexSessionState() {
  if (sessionStateHydrated.value) return
  const ns = cache.resolveNamespace()
  if (!ns) return
  sessionStateHydrated.value = true
  const saved = readIndexSessionState(ns.userId, ns.workspaceId)
  if (!saved) {
    searchText.value = ''
    mobileSearchOpen.value = false
    showJqlEditor.value = false
    jqlInput.value = ws.appliedJql.value
    resetListPage()
    return
  }
  searchText.value = saved.searchText
  mobileSearchOpen.value = saved.mobileSearchOpen
  showJqlEditor.value = saved.showJqlEditor
  jqlInput.value = saved.jqlInput || ws.appliedJql.value
  hydrateListPagination(saved)
}

watch(
  [searchText, mobileSearchOpen, showJqlEditor, jqlInput, listPage, listPageSize],
  () => {
    if (!ws.isMetaSyncedForActiveWorkspace.value) return
    const ns = cache.resolveNamespace()
    if (!ns || !sessionStateHydrated.value) return
    writeIndexSessionState(ns.userId, ns.workspaceId, {
      searchText: searchText.value,
      mobileSearchOpen: mobileSearchOpen.value,
      showJqlEditor: showJqlEditor.value,
      jqlInput: jqlInput.value,
      listPage: listPage.value,
      listPageSize: listPageSize.value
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
      if (ws.displayMode.value !== 'board') el.scrollLeft = pos.left
    }
    if (ws.displayMode.value === 'board') {
      const boardEl = resolveBoardHorizontalScrollEl()
      if (boardEl) boardEl.scrollLeft = pos.left
    }
  })
}

async function refreshAll(opts?: { force?: boolean }) {
  try {
    const targetWsId = routeWsId.value
    if (targetWsId) {
      if (opts?.force) {
        await ws.refreshMetadata({ force: true, expectedWorkspaceId: targetWsId })
      } else {
        const ok = await syncRouteWorkspace(targetWsId)
        if (!ok) return
      }
    } else {
      await ws.hydrateCachedMetadata()
      await ws.refreshMetadata(opts)
    }

    sessionStateHydrated.value = false
    hydrateIndexSessionState()
    const rawScope = typeof route.query.scope === 'string' ? route.query.scope : null
    const rawScopeId = typeof route.query.scopeId === 'string' ? route.query.scopeId : null
    if ((rawScope === 'project' || rawScope === 'cycle') && rawScopeId) {
      if (isScopeValidForWorkspace({
        scopeKind: rawScope,
        scopeId: rawScopeId,
        workspaceId: ws.activeWorkspaceId.value,
        projects: ws.meta.value.projects,
        cycles: ws.meta.value.cycles
      })) {
        ws.selectScope(rawScope, rawScopeId, { resetDisplayToList: true })
      }
      const cleanedQuery = { ...route.query }
      delete cleanedQuery.scope
      delete cleanedQuery.scopeId
      void router.replace({ query: cleanedQuery })
    }
    if (!showJqlEditor.value) {
      jqlInput.value = ws.appliedJql.value
    }
    void ws.refreshAvailableLabels()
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

watch(routeWsId, (nextWsId, prevWsId) => {
  if (nextWsId && prevWsId && !isSameWorkspaceId(nextWsId, prevWsId)) {
    clearFeedState()
    sessionStateHydrated.value = false
    searchText.value = ''
    mobileSearchOpen.value = false
    showJqlEditor.value = false
    jqlInput.value = ''
    void refreshAll()
  }
})

function hasCaptureShortcutQuery() {
  const raw = route.query.capture
  return Array.isArray(raw) ? raw.includes('1') : raw === '1'
}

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
  if (document.visibilityState === 'hidden') {
    captureIndexScroll()
    return
  }
  if (!navigator.onLine) return
  void refreshAll()
}

onMounted(() => {
  indexScrollEl = resolveIndexScrollEl()
  window.addEventListener('keydown', handleGlobalKeydown)
  window.addEventListener('online', handleBackgroundRevalidate)
  window.addEventListener('pagehide', captureIndexScroll)
  document.addEventListener('visibilitychange', handleBackgroundRevalidate)
  void refreshAll()
})

const isOnline = computed(() => !isOfflineNow())
const bulk = useWorkspaceBulkActions({
  api, toast, visibleTasks: sortedTasks, isOnline, refreshAll, refreshMetadata: ws.refreshMetadata
})

watch(
  [ws.scopeKind, ws.scopeId, ws.quickFilter, ws.readyOnly, ws.appliedJql, ws.selectedLabelIds, ws.displayMode, ws.sortField, ws.sortDir],
  () => {
    if (!ws.isMetaSyncedForActiveWorkspace.value) return
    forceRenderLargeGraph.value = false
    resetListPage()
    void loadWorkspaceData()
  },
  { deep: true }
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
    if (!ws.isMetaSyncedForActiveWorkspace.value) return
    resetListPage()
    void loadWorkspaceData()
  }, 220)
})

onBeforeUnmount(() => {
  captureIndexScroll()
})

onUnmounted(() => {
  window.removeEventListener('keydown', handleGlobalKeydown)
  window.removeEventListener('online', handleBackgroundRevalidate)
  window.removeEventListener('pagehide', captureIndexScroll)
  document.removeEventListener('visibilitychange', handleBackgroundRevalidate)
  if (searchTimer) clearTimeout(searchTimer)
})

// --- 导航与过滤交互 ---
function handleSelectScope(kind: ScopeKind, id: string) {
  ws.selectScope(kind, id, { resetDisplayToList: true })
  void ws.refreshAvailableLabels()
}

function handleOpenIssues() {
  ws.displayMode.value = 'list'
}

function handleToggleView(view: SavedViewItem) {
  ws.toggleViewFilter(view)
  jqlError.value = null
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
      jqlError.value = formatJqlValidationError(check)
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
  const wsId = routeWsId.value ?? ws.activeWorkspaceId.value
  const path = wsId ? getWorkspaceTaskPath(wsId, key) : `/tasks/${encodeURIComponent(key)}`
  void router.push(path)
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  ws.clearFilter()
  ws.scopeId.value = undefined
  await refreshAll({ force: true })
}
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
        <WorkspaceWorkbenchHeader
          v-model:search-text="searchText"
          v-model:mobile-search-open="mobileSearchOpen"
          v-model:show-jql-editor="showJqlEditor"
          v-model:jql-input="jqlInput"
          :current-heading="currentHeading"
          :loading="loading"
          :has-explicit-scope="hasExplicitScope"
          :cycle-progress="cycleProgress"
          :header-count-text="headerCountText"
          @open-create-task="openCreateTask"
          @refresh="refreshAll({ force: true })"
          @open-cycle-tasks="cycleTasksModalOpen = true"
          @open-create-view="openCreateViewModal"
          @apply-jql="applyCustomJql"
        />
      </template>

      <template #body>
        <div v-if="ws.meta.value.loaded && !hasExplicitScope" class="flex flex-col items-center justify-center py-20 text-center space-y-3">
          <UIcon name="i-lucide-folder-plus" class="size-9 text-muted" />
          <div class="text-sm font-medium text-default">
            {{ isGuestWorkspace ? '暂无授权给您的项目' : '尚未选择项目或 Cycle' }}
          </div>
          <p class="text-xs text-muted max-w-sm">
            {{ isGuestWorkspace
              ? '您当前以访客身份加入此工作区，请联系工作区管理员为您分配具体项目的访问权限。'
              : '先创建一个项目（或个人速记本）来承载任务；需要跨项目推进时，再通过左侧 Cycles 自行挑选任务加入。' }}
          </p>
          <UButton v-if="!isGuestWorkspace" size="sm" color="primary" icon="i-lucide-plus" label="新建项目" @click="openCreateProject" />
        </div>

        <div v-else class="space-y-3" :class="bulk.selectedTasks.value.length > 0 ? 'pb-[calc(9.5rem+env(safe-area-inset-bottom,0px))] sm:pb-24' : 'pb-safe-4'">
          <UAlert
            v-if="jqlError"
            color="error"
            variant="subtle"
            :title="jqlError"
            icon="i-lucide-alert-circle"
          />

          <WorkspaceWorkbenchContent
            v-model:include-closed="starMapIncludeClosed"
            v-model:force-render-large-graph="forceRenderLargeGraph"
            :sorted-tasks="sortedTasks"
            :grouped-list="groupedList"
            :loading="loading"
            :list-page="listPage"
            :list-page-size="listPageSize"
            :list-total-count="listTotalCount"
            :list-total-pages="listTotalPages"
            :board-column-pagination="boardColumnPagination"
            :scoped-star-map="scopedStarMap"
            :star-map-exceeds-limit="starMapExceedsLimit"
            :is-default-sort="isDefaultSort"
            :list-display-modified="listDisplayModified"
            :board-display-modified="boardDisplayModified"
            :is-cross-project-workflow-fallback="isCrossProjectWorkflowFallback"
            :effective-column-axis="effectiveColumnAxis"
            :selection-mode="bulk.selectionMode.value"
            :selected-ids="bulk.selectedIds.value"
            :selected-tasks-count="bulk.selectedTasks.value.length"
            @select-task="openTaskPage"
            @toggle-complete="handleToggleComplete"
            @toggle-select="bulk.toggleSelect"
            @toggle-select-all="bulk.toggleSelectAll"
            @enter-selection="bulk.enterSelectionMode"
            @exit-selection="bulk.exitSelectionMode"
            @update-page="goToListPage"
            @update-page-size="setListPageSize"
            @move-task="handleMoveTask"
            @load-more-column="loadMoreBoardColumn"
            @open-jql="showJqlEditor = true"
            @reset-list-display="resetListDisplay"
            @reset-board-display="resetBoardDisplay"
            @sort-field-change="handleSortFieldChange"
          />
        </div>
      </template>
    </UDashboardPanel>

    <WorkspaceWorkbenchModals
      v-model:create-task-open="createTaskOpen"
      v-model:create-view-open="createViewOpen"
      v-model:cycle-modal-open="cycleModalOpen"
      v-model:cycle-tasks-modal-open="cycleTasksModalOpen"
      v-model:project-modal-open="projectModalOpen"
      v-model:workspace-modal-open="workspaceModalOpen"
      :projects="ws.meta.value.projects"
      :cycles="ws.meta.value.cycles"
      :workflows="ws.meta.value.workflows"
      :active-project-id="ws.activeProject.value?.id"
      :active-cycle-id="ws.activeCycle.value?.id"
      :active-cycle="ws.activeCycle.value ?? null"
      :initial-jql="ws.appliedJql.value || jqlInput"
      :create-task-submitting="createTaskSubmitting"
      :create-view-submitting="createViewSubmitting"
      :create-view-error="createViewError"
      :cycle-submitting="cycleSubmitting"
      :project-submitting="projectSubmitting"
      :selected-tasks="bulk.selectedTasks.value"
      :available-labels="ws.availableLabels.value"
      :bulk-busy="bulk.busy.value"
      :bulk-progress="bulk.progress.value"
      :is-online="isOnline"
      @create-task="handleCreateTask"
      @create-view="handleCreateView"
      @create-cycle="handleCreateCycle"
      @cycle-tasks-changed="refreshAll"
      @create-project="handleCreateProject"
      @workspace-created="handleWorkspaceCreated"
      @bulk-move-to-project="bulk.moveToProject"
      @bulk-set-category="bulk.setCategory"
      @bulk-set-priority="bulk.setPriority"
      @bulk-add-labels="bulk.addLabels"
      @bulk-delete="bulk.deleteSelected"
      @bulk-clear="bulk.clear"
    />
  </UDashboardGroup>
</template>
