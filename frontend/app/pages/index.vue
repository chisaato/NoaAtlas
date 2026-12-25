<script setup lang="ts">
import type { ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import {
  CATEGORY_META,
  PRIORITY_META,
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type AclRole,
  type ProjectAclItem,
  type ProjectItem,
  type ProjectVisibility,
  type SavedViewItem,
  type StarMapGraph,
  type StateCategory,
  type TaskItem,
  type TaskPriority,
  type WorkspaceItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'

const STARMAP_SAFE_NODE_LIMIT = 80

const route = useRoute()
const router = useRouter()
const toast = useToast()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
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
const starMap = ref<StarMapGraph>({ nodes: [], edges: [] })
const loading = ref(false)
const captureSubmitting = ref(false)
const searchText = ref('')
const mobileSidebarOpen = ref(false)
const mobileSearchOpen = ref(false)
const mobileSearchInputRef = ref<{ inputRef?: HTMLInputElement | null } | null>(null)
const quickCaptureRef = ref<{ focus: () => void } | null>(null)
const pendingCaptureFocus = ref(false)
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
const projectModalMode = ref<'create' | 'edit'>('create')
const editingProject = ref<ProjectItem | null>(null)
const editingProjectAcl = ref<ProjectAclItem[]>([])
const projectSubmitting = ref(false)

const workspaceModalOpen = ref(false)
const workspaceModalMode = ref<'create' | 'manage'>('create')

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

const displaySettingsActive = computed(() =>
  ws.groupBy.value !== 'none' || ws.columnAxis.value !== 'category' || ws.compactDensity.value
)

// 列表分组结果（与看板行泳道共享同一份 groupBy 状态，切换模式不丢失）
const groupedList = computed(() => {
  const axis = ws.groupBy.value
  if (axis === 'none') {
    return [{ key: 'all', label: '', tasks: tasks.value }]
  }

  const groups = new Map<string, { label: string; tasks: TaskItem[] }>()
  for (const t of tasks.value) {
    let key = 'other'
    let label = '未分组'
    if (axis === 'category') {
      key = t.stateCategory
      label = CATEGORY_META[t.stateCategory].label
    } else if (axis === 'project') {
      key = t.projectId
      label = t.projectPrefix ? `${t.projectPrefix} · ${t.projectName}` : t.projectName
    } else if (axis === 'assignee') {
      key = t.assigneePrincipalId ?? 'unassigned'
      label = t.assigneeName ?? '未认领'
    } else if (axis === 'priority') {
      key = t.priority
      label = PRIORITY_META[t.priority].label
    }

    if (!groups.has(key)) {
      groups.set(key, { label, tasks: [] })
    }
    groups.get(key)!.tasks.push(t)
  }

  return Array.from(groups.entries()).map(([key, v]) => ({ key, ...v }))
})

// 星图子集裁剪：当叠加了 View / Ready / JQL / 搜索词时，仅展示当前子集的节点与内部边
const scopedStarMap = computed<StarMapGraph>(() => {
  if (!hasActiveFilter.value) {
    return starMap.value
  }
  const allowedIds = new Set(tasks.value.map(t => t.id))
  return {
    nodes: starMap.value.nodes.filter(n => allowedIds.has(n.id)),
    edges: starMap.value.edges.filter(e => allowedIds.has(e.source) && allowedIds.has(e.target))
  }
})

const starMapExceedsLimit = computed(() =>
  scopedStarMap.value.nodes.length > STARMAP_SAFE_NODE_LIMIT && !forceRenderLargeGraph.value
)

// --- 数据加载（范围 × 过滤正交查询，绝不发无范围星图全表请求） ---
let requestSeq = 0

async function loadWorkspaceData() {
  if (!ws.scopeId.value) {
    tasks.value = []
    starMap.value = { nodes: [], edges: [] }
    return
  }

  const seq = ++requestSeq
  const wantStarMap = ws.displayMode.value === 'starmap'
  loading.value = true
  jqlError.value = null

  try {
    const params: Parameters<typeof api.listTasks>[0] = {
      q: searchText.value.trim() || undefined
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
    if (ws.quickFilter.value === 'ready') {
      params.readyOnly = true
    }

    const [taskList, graphData] = await Promise.all([
      api.listTasks(params),
      wantStarMap
        ? api.getStarMap(
            ws.scopeKind.value === 'project'
              ? { projectId: ws.scopeId.value }
              : { cycleId: ws.scopeId.value }
          )
        : Promise.resolve(starMap.value)
    ])

    if (seq !== requestSeq) return

    tasks.value = taskList
    if (wantStarMap) {
      starMap.value = graphData
    }
  } catch (err) {
    if (seq !== requestSeq) return
    const msg = err instanceof Error ? err.message : '加载任务失败'
    if (ws.appliedJql.value.trim()) {
      jqlError.value = msg
    } else {
      toast.add({ title: '加载失败', description: msg, color: 'error' })
    }
  } finally {
    if (seq === requestSeq) {
      loading.value = false
    }
  }
}

async function refreshAll() {
  try {
    await ws.refreshMetadata()
    jqlInput.value = ws.appliedJql.value
    await loadWorkspaceData()
  } catch (err) {
    if (err instanceof Error && 'status' in err && (err as { status: number }).status === 401) {
      await router.replace('/login?redirect=/')
      return
    }
    if (err instanceof Error && err.name === 'AuthTransientError') {
      return
    }
    toast.add({
      title: '初始化失败',
      description: err instanceof Error ? err.message : '无法连接后端服务',
      color: 'error'
    })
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

// PWA Shortcut（/?capture=1）：清理 query 参数并聚焦速记输入框
async function consumeCaptureShortcut() {
  if (!hasCaptureShortcutQuery()) return
  pendingCaptureFocus.value = true
  const nextQuery = { ...route.query }
  delete nextQuery.capture
  await router.replace({ query: nextQuery })
}

watch(
  () => route.query.capture,
  () => {
    void consumeCaptureShortcut()
  },
  { immediate: true }
)

watch(
  [pendingCaptureFocus, hasExplicitScope, quickCaptureRef],
  ([pending, scoped, bar]) => {
    if (!pending || !scoped || !bar) return
    pendingCaptureFocus.value = false
    void nextTick(() => {
      bar.focus()
    })
  }
)

onMounted(() => {
  void refreshAll()
})

// 任意范围/过滤/展示切换时刷新数据，并重置大图放行标记
watch(
  [ws.scopeKind, ws.scopeId, ws.quickFilter, ws.appliedJql, ws.displayMode],
  () => {
    forceRenderLargeGraph.value = false
    void loadWorkspaceData()
  }
)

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

onUnmounted(() => {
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

  try {
    const check = await api.validateJql(q)
    if (!check.valid) {
      jqlError.value = formatJqlError(check)
      return
    }
    jqlError.value = null
    ws.activeViewId.value = undefined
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

// --- 任务创建 / 速记 / 状态流转 ---
async function handleQuickCapture(
  payload: { title: string; projectId?: string; emoji?: string; cycleId?: string; continuousAdd: boolean },
  done: (ok: boolean) => void
) {
  captureSubmitting.value = true
  try {
    const created = await api.createTask({
      title: payload.title,
      projectId: payload.projectId,
      emoji: payload.emoji,
      cycleId: payload.cycleId
    })
    done(true)
    const targetKey = getTaskRouteKey(created)
    if (payload.continuousAdd) {
      toast.add({
        title: `已录入 ${created.displayKey}`,
        description: created.title,
        color: 'success',
        actions: [{
          label: '打开',
          onClick: () => openTaskPage(targetKey)
        }]
      })
      await refreshAll()
      return
    }
    toast.add({
      title: `已录入 ${created.displayKey}`,
      description: created.title,
      color: 'success'
    })
    await refreshAll()
    openTaskPage(targetKey)
  } catch (err) {
    done(false)
    toast.add({
      title: '录入失败',
      description: err instanceof Error ? err.message : '请检查项目权限',
      color: 'error'
    })
  } finally {
    captureSubmitting.value = false
  }
}

async function handleCreateTask(
  payload: {
    title: string
    projectId?: string
    priority: TaskPriority
    cycleId?: string
    emoji?: string
    descriptionMd?: string
    continuousAdd: boolean
  },
  done: (ok: boolean) => void
) {
  createTaskSubmitting.value = true
  try {
    const created = await api.createTask({
      title: payload.title,
      projectId: payload.projectId,
      priority: payload.priority,
      cycleId: payload.cycleId,
      emoji: payload.emoji,
      descriptionMd: payload.descriptionMd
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
      await refreshAll()
      return
    }
    createTaskOpen.value = false
    toast.add({
      title: `已创建 ${created.displayKey}`,
      description: created.title,
      color: 'success'
    })
    await refreshAll()
    openTaskPage(targetKey)
  } catch (err) {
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
  try {
    await api.updateTask(task.id, { targetCategory })
    await loadWorkspaceData()
    await ws.refreshMetadata()
  } catch (err) {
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
  try {
    await api.updateTask(task.id, {
      targetCategory: target.category,
      stateId: target.stateId,
      priority: target.priority
    })
    await loadWorkspaceData()
    await ws.refreshMetadata()
  } catch (err) {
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
    ws.activeViewId.value = created.id
    ws.appliedJql.value = created.jql
    ws.quickFilter.value = 'all'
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
  projectModalMode.value = 'create'
  editingProject.value = null
  editingProjectAcl.value = []
  projectModalOpen.value = true
}

async function openEditProject(proj: ProjectItem) {
  projectModalMode.value = 'edit'
  editingProject.value = proj
  projectModalOpen.value = true
  try {
    editingProjectAcl.value = await api.listProjectAcl(proj.id)
  } catch {
    editingProjectAcl.value = []
  }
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

async function handleUpdateProject(
  id: string,
  payload: {
    name?: string
    description?: string
    keyPrefix?: string
    clearKeyPrefix?: boolean
    isImplicit?: boolean
    visibility?: ProjectVisibility
    workflowId?: string
  }
) {
  projectSubmitting.value = true
  try {
    await api.updateProject(id, payload)
    projectModalOpen.value = false
    toast.add({ title: '项目设置已保存', color: 'success' })
    await refreshAll()
  } catch (err) {
    toast.add({
      title: '保存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    projectSubmitting.value = false
  }
}

async function handleUpsertAcl(projectId: string, principalId: string, role: AclRole) {
  try {
    await api.upsertProjectAcl(projectId, { principalId, role })
    editingProjectAcl.value = await api.listProjectAcl(projectId)
    await ws.refreshMetadata()
  } catch (err) {
    toast.add({
      title: '授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

async function handleDeleteAcl(projectId: string, principalId: string) {
  try {
    await api.deleteProjectAcl(projectId, principalId)
    editingProjectAcl.value = await api.listProjectAcl(projectId)
  } catch (err) {
    toast.add({
      title: '移除授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  ws.clearFilter()
  ws.scopeId.value = undefined
  await refreshAll()
}

function openCreateWorkspace() {
  workspaceModalMode.value = 'create'
  workspaceModalOpen.value = true
}

function openManageWorkspace() {
  workspaceModalMode.value = 'manage'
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

async function handleWorkspaceUpdated() {
  await ws.refreshMetadata()
}

async function handleWorkspaceDeleted() {
  ws.activeWorkspaceId.value = null
  ws.clearFilter()
  ws.scopeId.value = undefined
  await refreshAll()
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
      @manage-workspace="openManageWorkspace"
      @select-scope="handleSelectScope"
      @open-issues="handleOpenIssues"
      @toggle-view="handleToggleView"
      @delete-view="handleDeleteView"
      @open-create-task="openCreateTask"
      @open-create-project="openCreateProject"
      @open-edit-project="openEditProject"
      @open-create-cycle="cycleModalOpen = true"
      @open-create-view="openCreateViewModal"
      @switch-principal="handleSwitchPrincipal"
    />

    <UDashboardPanel>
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

                <!-- 常驻「显示」设置按钮：所有展示模式下始终存在，不忽隐忽现 -->
                <UPopover class="hidden md:block">
                  <UButton
                    size="sm"
                    :color="displaySettingsActive ? 'primary' : 'neutral'"
                    :variant="displaySettingsActive ? 'soft' : 'outline'"
                    icon="i-lucide-sliders-horizontal"
                    label="显示"
                  />

                  <template #content>
                    <div class="w-76 p-4 space-y-3.5">
                      <UFormField label="行分组 / 泳道">
                        <USelect
                          v-model="ws.groupBy.value"
                          :items="groupByItems"
                          size="sm"
                          class="w-full"
                        />
                      </UFormField>

                      <UFormField label="看板列轴">
                        <USelect
                          v-model="ws.columnAxis.value"
                          :items="columnAxisItems"
                          size="sm"
                          class="w-full"
                        />
                        <p
                          v-if="isCrossProjectWorkflowFallback"
                          class="mt-1.5 text-xs text-warning"
                        >
                          当前为跨项目 Cycle，各项目工作流不同，看板已按阶段三态对齐。
                        </p>
                      </UFormField>

                      <div class="flex items-center justify-between pt-2.5 border-t border-default">
                        <UCheckbox
                          v-model="ws.compactDensity.value"
                          label="紧凑列表密度"
                          size="sm"
                        />
                        <UButton
                          v-if="displaySettingsActive"
                          size="xs"
                          color="neutral"
                          variant="ghost"
                          label="重置"
                          @click="() => { ws.groupBy.value = 'none'; ws.columnAxis.value = 'category'; ws.compactDensity.value = false }"
                        />
                      </div>
                    </div>
                  </template>
                </UPopover>

                <UButton
                  size="sm"
                  color="primary"
                  icon="i-lucide-plus"
                  aria-label="新建任务"
                  @click="openCreateTask"
                >
                  <span class="hidden sm:inline">新建任务</span>
                </UButton>

                <UButton
                  size="sm"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-refresh-cw"
                  :loading="loading"
                  aria-label="刷新任务列表"
                  @click="refreshAll"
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

        <!-- 移动端核心上下文与过滤条（< md）：保留全部/Ready、当前 View/JQL 取消芯片及 Cycle 进度与管理任务 -->
        <div
          v-if="hasExplicitScope"
          class="md:hidden flex flex-wrap items-center justify-between gap-1.5 border-b border-default bg-elevated/20 px-3 py-1.5"
        >
          <div class="flex flex-wrap items-center gap-1.5 min-w-0">
            <UButton
              size="xs"
              :color="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
              label="全部"
              @click="ws.clearFilter()"
            />
            <UButton
              size="xs"
              :color="ws.quickFilter.value === 'ready' ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'ready' ? 'soft' : 'ghost'"
              icon="i-lucide-zap"
              label="Ready"
              @click="ws.quickFilter.value = ws.quickFilter.value === 'ready' ? 'all' : 'ready'"
            />

            <UBadge
              v-if="ws.activeView.value"
              color="primary"
              variant="soft"
              size="xs"
              class="gap-1 max-w-44"
            >
              <span class="truncate">{{ ws.activeView.value.name }}</span>
              <button
                type="button"
                class="shrink-0 hover:text-default"
                aria-label="取消视图过滤"
                @click="ws.clearFilter()"
              >
                <UIcon name="i-lucide-x" class="size-3" />
              </button>
            </UBadge>

            <UBadge
              v-else-if="ws.appliedJql.value"
              color="primary"
              variant="soft"
              size="xs"
              class="gap-1 font-mono max-w-44"
            >
              <span class="truncate">JQL</span>
              <button
                type="button"
                class="shrink-0 hover:text-default"
                aria-label="清空 JQL"
                @click="ws.clearFilter()"
              >
                <UIcon name="i-lucide-x" class="size-3" />
              </button>
            </UBadge>
          </div>

          <div v-if="ws.activeCycle.value" class="flex items-center gap-2 shrink-0">
            <div class="flex items-center gap-1.5">
              <div class="h-1.5 w-14 rounded-full bg-elevated overflow-hidden">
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
          </div>
          <span v-else class="font-mono text-xs text-muted tabular-nums shrink-0">
            {{ tasks.length }} 条
          </span>
        </div>

        <!-- 第二层：过滤条（View 与 JQL 叠加到当前范围，不绑定死展示形态） -->
        <div
          v-if="hasExplicitScope"
          class="hidden md:flex flex-wrap items-center justify-between gap-2 border-b border-default bg-elevated/20 px-4 py-2"
        >
          <div class="flex flex-wrap items-center gap-2 min-w-0">
            <!-- 范围属性标签 -->
            <UBadge
              v-if="ws.activeProject.value"
              color="neutral"
              variant="subtle"
              size="sm"
            >
              {{ ws.activeProject.value.isImplicit ? '速记本' : ws.activeProject.value.effectiveWorkflow.name }}
            </UBadge>

            <template v-else-if="ws.activeCycle.value">
              <UBadge :color="ws.activeCycle.value.isActive ? 'success' : 'neutral'" variant="subtle" size="sm">
                {{ ws.activeCycle.value.isActive ? '进行中 Cycle' : '规划中 Cycle' }}
              </UBadge>
              <div class="flex items-center gap-2 px-1">
                <div class="h-1.5 w-20 rounded-full bg-elevated overflow-hidden">
                  <div class="h-full bg-primary transition-all" :style="{ width: `${cycleProgress}%` }" />
                </div>
                <span class="font-mono text-xs text-muted tabular-nums">
                  {{ ws.activeCycle.value.closedCount }}/{{ ws.activeCycle.value.taskCount }}
                </span>
              </div>
              <UButton
                size="sm"
                color="neutral"
                variant="outline"
                icon="i-lucide-list-plus"
                label="管理 Cycle 任务"
                @click="cycleTasksModalOpen = true"
              />
            </template>

            <div class="h-4 w-px bg-default mx-0.5" />

            <!-- 快捷过滤 -->
            <UButton
              size="sm"
              :color="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
              label="全部"
              @click="ws.clearFilter()"
            />
            <UButton
              size="sm"
              :color="ws.quickFilter.value === 'ready' ? 'primary' : 'neutral'"
              :variant="ws.quickFilter.value === 'ready' ? 'soft' : 'ghost'"
              icon="i-lucide-zap"
              label="可推进 Ready"
              @click="ws.quickFilter.value = ws.quickFilter.value === 'ready' ? 'all' : 'ready'"
            />

            <!-- 已套用的 View 过滤器芯片 -->
            <UBadge
              v-if="ws.activeView.value"
              color="primary"
              variant="soft"
              size="sm"
              class="gap-1.5"
            >
              <span>View: {{ ws.activeView.value.name }}</span>
              <button
                type="button"
                class="hover:text-default"
                aria-label="取消视图过滤"
                @click="ws.clearFilter()"
              >
                <UIcon name="i-lucide-x" class="size-3.5" />
              </button>
            </UBadge>

            <UBadge
              v-else-if="ws.appliedJql.value"
              color="primary"
              variant="soft"
              size="sm"
              class="gap-1.5 font-mono"
            >
              <span>JQL: {{ ws.appliedJql.value }}</span>
              <button
                type="button"
                class="hover:text-default"
                aria-label="清空 JQL"
                @click="ws.clearFilter()"
              >
                <UIcon name="i-lucide-x" class="size-3.5" />
              </button>
            </UBadge>
          </div>

          <div class="flex items-center gap-2 shrink-0">
            <UButton
              size="sm"
              :color="showJqlEditor || ws.appliedJql.value ? 'primary' : 'neutral'"
              variant="ghost"
              icon="i-lucide-terminal"
              label="JQL"
              @click="showJqlEditor = !showJqlEditor"
            />
            <UButton
              v-if="ws.appliedJql.value && !ws.activeView.value"
              size="sm"
              color="primary"
              variant="soft"
              icon="i-lucide-bookmark-plus"
              label="存为 View"
              @click="openCreateViewModal"
            />
            <span class="font-mono text-xs text-muted tabular-nums">
              {{ ws.displayMode.value === 'starmap' ? `${scopedStarMap.nodes.length} 节点` : `${tasks.length} 条` }}
            </span>
          </div>
        </div>

        <!-- 可折叠 JQL 编辑行 -->
        <div
          v-if="hasExplicitScope && showJqlEditor"
          class="hidden md:flex items-center gap-2 border-b border-default bg-default px-4 py-2.5"
        >
          <form class="flex flex-1 items-center gap-2" @submit.prevent="applyCustomJql">
            <UInput
              v-model="jqlInput"
              icon="i-lucide-terminal"
              size="sm"
              placeholder="在当前范围内过滤，如: category != Closed AND priority in (Urgent, High)"
              class="flex-1 max-w-2xl font-mono"
            />
            <UButton type="submit" size="sm" color="neutral" variant="soft" label="应用" />
            <UButton
              v-if="ws.appliedJql.value"
              size="sm"
              color="neutral"
              variant="ghost"
              label="清空"
              @click="ws.clearFilter()"
            />
            <UButton
              size="sm"
              color="primary"
              variant="ghost"
              icon="i-lucide-bookmark-plus"
              label="存为 View"
              @click="openCreateViewModal"
            />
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

          <QuickCaptureBar
            ref="quickCaptureRef"
            :projects="ws.meta.value.projects"
            :default-project-id="ws.activeProject.value?.id"
            :active-cycle-id="ws.activeCycle.value?.id"
            :submitting="captureSubmitting"
            @submit="handleQuickCapture"
          />

          <!-- 移动端 (< md) 保持克制：快速录入 + 素净列表 -->
          <div class="md:hidden">
            <TaskListView
              :tasks="tasks"
              :loading="loading"
              :show-project-badge="ws.scopeKind.value === 'cycle'"
              :compact="ws.compactDensity.value"
              @select="openTaskPage"
              @toggle-complete="handleToggleComplete"
            />
          </div>

          <!-- 桌面端 (md+) -->
          <div class="hidden md:block">
            <!-- 列表模式（支持按 groupBy 行分组） -->
            <template v-if="ws.displayMode.value === 'list'">
              <div class="space-y-4">
                <div v-for="group in groupedList" :key="group.key" class="space-y-1.5">
                  <div v-if="group.label" class="flex items-center gap-2 px-1 text-xs font-medium text-muted">
                    <span>{{ group.label }}</span>
                    <span class="font-mono text-xs">{{ group.tasks.length }}</span>
                  </div>
                  <TaskListView
                    :tasks="group.tasks"
                    :loading="loading"
                    :show-project-badge="ws.scopeKind.value === 'cycle'"
                    :compact="ws.compactDensity.value"
                    @select="openTaskPage"
                    @toggle-complete="handleToggleComplete"
                  />
                </div>
              </div>
            </template>

            <!-- 看板模式（泳道由常驻显示设置 groupBy 驱动，不再单独占顶栏 Tab） -->
            <TaskBoardView
              v-else-if="ws.displayMode.value === 'board'"
              :tasks="tasks"
              :projects="ws.meta.value.projects"
              :active-project="ws.activeProject.value"
              :column-axis="effectiveColumnAxis"
              :swimlane-axis="ws.groupBy.value"
              @select="openTaskPage"
              @move-task="handleMoveTask"
              @toggle-complete="handleToggleComplete"
            />

            <!-- 星图模式（强制显式范围 + 过滤子集裁剪 + 大图节点门槛） -->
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
                :graph="scopedStarMap"
                :loading="loading"
                @select-node="openTaskPage"
              />
            </template>
          </div>
        </div>
      </template>
    </UDashboardPanel>

    <!-- 居中弹窗：新建任务 / 新建 View / 新建 Cycle / 管理 Cycle 任务 / 项目设置 -->
    <CreateTaskModal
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
      :mode="projectModalMode"
      :project="editingProject"
      :projects="ws.meta.value.projects"
      :workflows="ws.meta.value.workflows"
      :principals="ws.meta.value.principals"
      :acl-entries="editingProjectAcl"
      :submitting="projectSubmitting"
      @create="handleCreateProject"
      @update="handleUpdateProject"
      @upsert-acl="handleUpsertAcl"
      @delete-acl="handleDeleteAcl"
    />

    <WorkspaceModal
      v-model:open="workspaceModalOpen"
      :mode="workspaceModalMode"
      :workspace="ws.activeWorkspace.value"
      :principals="ws.meta.value.principals"
      :current-principal-id="ws.meta.value.me?.principalId"
      @created="handleWorkspaceCreated"
      @updated="handleWorkspaceUpdated"
      @deleted="handleWorkspaceDeleted"
    />
  </UDashboardGroup>
</template>
