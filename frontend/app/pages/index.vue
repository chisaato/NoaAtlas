<script setup lang="ts">
import type { ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import type {
  AclRole,
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  ProjectAclItem,
  ProjectItem,
  ProjectVisibility,
  SavedViewItem,
  StarMapGraph,
  StateCategory,
  TaskDetail,
  TaskItem,
  TaskLinkType,
  TaskPriority,
  ViewDisplayType,
  WorkflowItem
} from '~/types/atlas'

const toast = useToast()
const colorMode = useColorMode()
const api = useAtlasApi()

// --- 核心状态 ---
const me = ref<PrincipalContext | null>(null)
const principals = ref<PrincipalItem[]>([])
const workflows = ref<WorkflowItem[]>([])
const projects = ref<ProjectItem[]>([])
const cycles = ref<CycleItem[]>([])
const savedViews = ref<SavedViewItem[]>([])
const tasks = ref<TaskItem[]>([])
const starMap = ref<StarMapGraph>({ nodes: [], edges: [] })

const loading = ref(false)
const captureSubmitting = ref(false)

// --- 当前作用域与视图控制 ---
type ScopeMode = 'all' | 'ready' | 'implicit' | 'project' | 'cycle' | 'view'
const scopeMode = ref<ScopeMode>('all')
const activeProjectId = ref<string | undefined>(undefined)
const activeCycleId = ref<string | undefined>(undefined)
const activeViewId = ref<string | undefined>(undefined)

const desktopMode = ref<'list' | 'board' | 'swimlane' | 'starmap'>('board')
const columnAxis = ref<ColumnAxis>('category')
const swimlaneAxis = ref<SwimlaneAxis>('project')
const searchText = ref('')
const jqlInput = ref('')
const appliedJql = ref('')
const jqlError = ref<string | null>(null)

// --- 详情与弹窗 ---
const detailOpen = ref(false)
const activeTaskDetail = ref<TaskDetail | null>(null)

const projectModalOpen = ref(false)
const projectModalMode = ref<'create' | 'edit'>('create')
const editingProject = ref<ProjectItem | null>(null)
const editingProjectAcl = ref<ProjectAclItem[]>([])
const projectSubmitting = ref(false)

const cycleModalOpen = ref(false)
const cycleSubmitting = ref(false)

const saveViewModalOpen = ref(false)
const saveViewName = ref('')
// 已保存视图的待确认删除项（二次确认）
const pendingDeleteViewId = ref<string | null>(null)

const activeProject = computed(() =>
  projects.value.find(p => p.id === activeProjectId.value)
)

const implicitProjects = computed(() =>
  projects.value.filter(p => p.isImplicit)
)

const formalProjects = computed(() =>
  projects.value
    .filter(p => !p.isImplicit)
    .map(p => ({
      ...p,
      depth: Math.max(0, p.path.split('.').length - 1)
    }))
)

const currentHeading = computed(() => {
  if (scopeMode.value === 'project' && activeProject.value) {
    return activeProject.value.keyPrefix
      ? `${activeProject.value.keyPrefix} · ${activeProject.value.name}`
      : activeProject.value.name
  }
  if (scopeMode.value === 'cycle') {
    const c = cycles.value.find(x => x.id === activeCycleId.value)
    return c ? c.name : 'Cycle'
  }
  if (scopeMode.value === 'view') {
    const v = savedViews.value.find(x => x.id === activeViewId.value)
    return v ? v.name : '自定义视图'
  }
  if (scopeMode.value === 'ready') return '可推进 (Ready)'
  if (scopeMode.value === 'implicit') return '个人速记'
  return '全部任务'
})

// 页面标题：站点默认「Noa.Atlas」见 nuxt.config.ts 的 app.head，这里随当前作用域动态更新
useHead({
  title: () => `${currentHeading.value} · Noa.Atlas`
})

const effectiveColumnAxis = computed<ColumnAxis>(() => {
  if (columnAxis.value === 'state' && !activeProject.value) {
    return 'category'
  }
  return columnAxis.value
})

const effectiveSwimlaneAxis = computed<SwimlaneAxis>(() =>
  desktopMode.value === 'swimlane'
    ? (swimlaneAxis.value === 'none' ? 'project' : swimlaneAxis.value)
    : 'none'
)

const principalSwitchItems = computed(() =>
  principals.value
    .filter(p => p.type === 'User')
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
)

async function loadMetadata() {
  const [meRes, principalList, workflowList, projectList, cycleList, viewList] = await Promise.all([
    api.getMe(),
    api.listPrincipals(),
    api.listWorkflows(),
    api.listProjects(),
    api.listCycles(),
    api.listViews()
  ])
  me.value = meRes
  principals.value = principalList
  workflows.value = workflowList
  projects.value = projectList
  cycles.value = cycleList
  savedViews.value = viewList
}

// 自增请求序号：仅保留最后一次发起的加载结果，丢弃过期（乱序返回）的响应
let requestSeq = 0

async function loadWorkspaceData() {
  const seq = ++requestSeq
  const wantStarMap = desktopMode.value === 'starmap'
  loading.value = true
  jqlError.value = null
  try {
    const params: Parameters<typeof api.listTasks>[0] = {
      q: searchText.value.trim() || undefined
    }

    if (appliedJql.value.trim()) {
      params.jql = appliedJql.value.trim()
    } else if (scopeMode.value === 'ready') {
      params.readyOnly = true
    } else if (scopeMode.value === 'implicit') {
      params.jql = 'isImplicit = true'
    } else if (scopeMode.value === 'project' && activeProjectId.value) {
      params.projectId = activeProjectId.value
      params.includeSubtree = true
    } else if (scopeMode.value === 'cycle' && activeCycleId.value) {
      params.cycleId = activeCycleId.value
    }

    const [taskList, graphData] = await Promise.all([
      api.listTasks(params),
      wantStarMap
        ? api.getStarMap({
            projectId: scopeMode.value === 'project' ? activeProjectId.value : undefined,
            cycleId: scopeMode.value === 'cycle' ? activeCycleId.value : undefined
          })
        : Promise.resolve(starMap.value)
    ])

    if (seq !== requestSeq) {
      return
    }

    tasks.value = taskList
    if (wantStarMap) {
      starMap.value = graphData
    }
  } catch (err) {
    if (seq !== requestSeq) {
      return
    }
    const msg = err instanceof Error ? err.message : '加载任务失败'
    if (appliedJql.value.trim()) {
      jqlError.value = msg
    } else {
      toast.add({ title: '加载失败', description: msg, color: 'error' })
    }
  } finally {
    // 仅当本次仍是最新请求时才关闭 loading，避免被后续请求的 loading 态提前清掉
    if (seq === requestSeq) {
      loading.value = false
    }
  }
}

async function refreshAll() {
  try {
    await loadMetadata()
    await loadWorkspaceData()
  } catch (err) {
    toast.add({
      title: '初始化失败',
      description: err instanceof Error ? err.message : '无法连接后端服务',
      color: 'error'
    })
  }
}

onMounted(() => {
  void refreshAll()
})

// 作用域 / 视图模式 / 已应用 JQL 任一变化都统一由此处触发加载：
// appliedJql 纳入监听后，selectScope 清空 JQL 但 scopeMode 等未变时也能正确刷新
watch([scopeMode, activeProjectId, activeCycleId, desktopMode, appliedJql], () => {
  void loadWorkspaceData()
})

let searchTimer: ReturnType<typeof setTimeout> | null = null
watch(searchText, () => {
  if (searchTimer) clearTimeout(searchTimer)
  searchTimer = setTimeout(() => {
    void loadWorkspaceData()
  }, 220)
})

// 仅变更状态，不直接发起加载（由上方 watch 统一触发，避免并发重复请求）
function selectScope(next: ScopeMode, id?: string) {
  pendingDeleteViewId.value = null
  appliedJql.value = ''
  jqlInput.value = ''
  jqlError.value = null
  scopeMode.value = next
  activeProjectId.value = next === 'project' ? id : undefined
  activeCycleId.value = next === 'cycle' ? id : undefined
  activeViewId.value = undefined
  if (next === 'implicit') {
    desktopMode.value = 'list'
  }
}

function applySavedView(view: SavedViewItem) {
  pendingDeleteViewId.value = null
  scopeMode.value = 'view'
  activeViewId.value = view.id
  activeProjectId.value = undefined
  activeCycleId.value = undefined
  jqlInput.value = view.jql
  jqlError.value = null
  appliedJql.value = view.jql

  // displayType 与后端 ViewDisplayType 枚举对齐：星图对应 Constellation
  switch (view.displayType) {
    case 'List':
      desktopMode.value = 'list'
      break
    case 'Swimlane':
      desktopMode.value = 'swimlane'
      break
    case 'Constellation':
      desktopMode.value = 'starmap'
      break
    default:
      desktopMode.value = 'board'
  }

  if (view.columnAxis === 'priority' || view.columnAxis === 'state' || view.columnAxis === 'category') {
    columnAxis.value = view.columnAxis
  }
  if (view.swimlaneAxis === 'project' || view.swimlaneAxis === 'assignee' || view.swimlaneAxis === 'priority' || view.swimlaneAxis === 'none') {
    swimlaneAxis.value = view.swimlaneAxis
  }
  // 不显式调用 loadWorkspaceData：作用域/appliedJql/视图模式的变化由 watch 触发加载
}

async function applyJql() {
  const q = jqlInput.value.trim()
  if (!q) {
    clearJql()
    return
  }

  try {
    const check = await api.validateJql(q)
    if (!check.valid) {
      jqlError.value = formatJqlError(check)
      return
    }
    jqlError.value = null
    if (appliedJql.value === q) {
      // 同一 JQL 再次点击“筛选”：watch 不会触发，显式刷新一次
      void loadWorkspaceData()
      return
    }
    appliedJql.value = q
  } catch (err) {
    jqlError.value = err instanceof Error ? err.message : 'JQL 校验失败'
  }
}

function formatJqlError(check: { error?: string; line?: number; column?: number }): string {
  const base = check.error || 'JQL 语法有误'
  return typeof check.line === 'number' && typeof check.column === 'number'
    ? `${base}（第 ${check.line} 行，第 ${check.column} 列）`
    : base
}

function clearJql() {
  jqlInput.value = ''
  appliedJql.value = ''
  jqlError.value = null
  // appliedJql 变化由 watch 触发加载
}

async function handleQuickCapture(
  payload: { title: string; projectId?: string; emoji?: string; cycleId?: string },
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
    // 先确认成功让录入条立即清空，再刷新列表
    done(true)
    toast.add({
      title: `已录入 ${created.displayKey}`,
      description: created.title,
      color: 'success'
    })
    await refreshAll()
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

async function handleToggleComplete(task: TaskItem) {
  const targetCategory: StateCategory = task.stateCategory === 'Closed' ? 'Open' : 'Closed'
  try {
    await api.updateTask(task.id, { targetCategory })
    await loadWorkspaceData()
    if (activeTaskDetail.value?.id === task.id) {
      activeTaskDetail.value = await api.getTask(task.id)
    }
  } catch (err) {
    toast.add({ title: '状态更新失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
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
  } catch (err) {
    toast.add({ title: '移动失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function openTaskDetail(idOrKey: string) {
  try {
    activeTaskDetail.value = await api.getTask(idOrKey)
    detailOpen.value = true
  } catch (err) {
    toast.add({ title: '读取任务失败', description: err instanceof Error ? err.message : '未找到任务', color: 'error' })
  }
}

// done：详情面板需要感知结果的字段（如标题）在成功/失败后回调
async function patchTaskDetail(idOrKey: string, payload: Record<string, unknown>, done?: (ok: boolean) => void) {
  try {
    activeTaskDetail.value = await api.updateTask(idOrKey, payload)
    done?.(true)
    await refreshAll()
  } catch (err) {
    done?.(false)
    toast.add({ title: '更新失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function deleteTaskDetail(idOrKey: string) {
  try {
    await api.deleteTask(idOrKey)
    detailOpen.value = false
    activeTaskDetail.value = null
    toast.add({ title: '任务已删除', color: 'neutral' })
    await refreshAll()
  } catch (err) {
    toast.add({ title: '删除失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function commentTaskDetail(idOrKey: string, contentMd: string) {
  try {
    await api.addComment(idOrKey, contentMd)
    activeTaskDetail.value = await api.getTask(idOrKey)
  } catch (err) {
    toast.add({ title: '发送失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function addChildTask(parentId: string, projectId: string, title: string) {
  try {
    await api.createTask({ projectId, parentTaskId: parentId, title })
    activeTaskDetail.value = await api.getTask(parentId)
    await refreshAll()
  } catch (err) {
    toast.add({ title: '添加子任务失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

// done：成功后才通知详情面板清空已选目标（失败如依赖成环时保留，便于重试）
async function addTaskLink(
  sourceKey: string,
  targetKey: string,
  linkType: TaskLinkType,
  done: (ok: boolean) => void
) {
  try {
    await api.addLink(sourceKey, targetKey, linkType)
    done(true)
    activeTaskDetail.value = await api.getTask(sourceKey)
    await loadWorkspaceData()
  } catch (err) {
    done(false)
    toast.add({ title: '连线被拒绝', description: err instanceof Error ? err.message : '检测到依赖成环', color: 'error' })
  }
}

async function removeTaskLink(sourceKey: string, targetKey: string, linkType: TaskLinkType) {
  try {
    await api.removeLink(sourceKey, targetKey, linkType)
    if (activeTaskDetail.value) {
      activeTaskDetail.value = await api.getTask(activeTaskDetail.value.id)
    }
    await loadWorkspaceData()
  } catch (err) {
    toast.add({ title: '移除失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function toggleTaskCycle(cycleId: string, taskKey: string, attached: boolean) {
  try {
    if (attached) {
      await api.removeTaskFromCycle(cycleId, taskKey)
    } else {
      await api.addTaskToCycle(cycleId, taskKey)
    }
    activeTaskDetail.value = await api.getTask(taskKey)
    await refreshAll()
  } catch (err) {
    toast.add({ title: 'Cycle 更新失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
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
    await refreshAll()
  } catch (err) {
    toast.add({ title: '创建项目失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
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
    toast.add({ title: '保存失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    projectSubmitting.value = false
  }
}

async function handleUpsertAcl(projectId: string, principalId: string, role: AclRole) {
  try {
    await api.upsertProjectAcl(projectId, { principalId, role })
    editingProjectAcl.value = await api.listProjectAcl(projectId)
    await loadMetadata()
  } catch (err) {
    toast.add({ title: '授权失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleDeleteAcl(projectId: string, principalId: string) {
  try {
    await api.deleteProjectAcl(projectId, principalId)
    editingProjectAcl.value = await api.listProjectAcl(projectId)
  } catch (err) {
    toast.add({ title: '移除授权失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleCreateCycle(payload: { name: string; goal?: string; isActive: boolean }) {
  cycleSubmitting.value = true
  try {
    const created = await api.createCycle(payload)
    cycleModalOpen.value = false
    toast.add({ title: `已创建 Cycle：${created.name}`, color: 'success' })
    // 仅刷新元数据（Cycle 列表）；任务列表由下方 selectScope 引发的 watch 统一加载，不再与 refreshAll 重复请求
    await loadMetadata().catch((err) => {
      toast.add({ title: '刷新元数据失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    })
    selectScope('cycle', created.id)
  } catch (err) {
    toast.add({ title: '创建 Cycle 失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    cycleSubmitting.value = false
  }
}

// 已保存视图删除：首次点击进入待确认，再次点击才真正删除
function requestDeleteView(view: SavedViewItem) {
  pendingDeleteViewId.value = view.id
}

let pendingDeleteTimer: ReturnType<typeof setTimeout> | null = null
watch(pendingDeleteViewId, (id) => {
  if (pendingDeleteTimer) clearTimeout(pendingDeleteTimer)
  pendingDeleteTimer = null
  if (id === null) return
  // 一段时间未确认则自动取消，避免“确认删除”长期滞留
  pendingDeleteTimer = setTimeout(() => {
    pendingDeleteViewId.value = null
  }, 5000)
})

async function handleDeleteView(view: SavedViewItem) {
  if (pendingDeleteTimer) {
    clearTimeout(pendingDeleteTimer)
    pendingDeleteTimer = null
  }
  pendingDeleteViewId.value = null
  try {
    await api.deleteView(view.id)
    savedViews.value = await api.listViews()
    if (scopeMode.value === 'view' && activeViewId.value === view.id) {
      selectScope('all')
    }
    toast.add({ title: '已删除视图', description: view.name, color: 'neutral' })
  } catch (err) {
    toast.add({ title: '删除视图失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function submitSaveView() {
  if (!saveViewName.value.trim()) return
  // 与后端 ViewDisplayType 枚举对齐：星图对应 Constellation
  const displayType: ViewDisplayType =
    desktopMode.value === 'list'
      ? 'List'
      : desktopMode.value === 'swimlane'
        ? 'Swimlane'
        : desktopMode.value === 'starmap'
          ? 'Constellation'
          : 'Board'
  try {
    await api.createView({
      name: saveViewName.value.trim(),
      jql: appliedJql.value,
      displayType,
      columnAxis: effectiveColumnAxis.value,
      swimlaneAxis: effectiveSwimlaneAxis.value,
      isPinned: true
    })
    saveViewModalOpen.value = false
    saveViewName.value = ''
    await loadMetadata()
    toast.add({ title: '视图已保存', color: 'success' })
  } catch (err) {
    toast.add({ title: '保存视图失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function switchPrincipal(id: string) {
  api.activePrincipalId.value = id
  pendingDeleteViewId.value = null
  scopeMode.value = 'all'
  activeProjectId.value = undefined
  activeCycleId.value = undefined
  activeViewId.value = undefined
  appliedJql.value = ''
  jqlInput.value = ''
  await refreshAll()
}

onUnmounted(() => {
  if (searchTimer) clearTimeout(searchTimer)
  if (pendingDeleteTimer) clearTimeout(pendingDeleteTimer)
})
</script>

<template>
  <!-- storage-key 独立命名，避免与其他 Nuxt UI Dashboard（默认 "dashboard"）共用侧栏尺寸/折叠状态 -->
  <UDashboardGroup storage-key="noa-atlas">
    <UDashboardSidebar collapsible resizable>
      <template #header="{ collapsed }">
        <div class="flex w-full items-center justify-between gap-2 px-1">
          <div class="flex items-center gap-2 min-w-0">
            <div class="flex size-7 shrink-0 items-center justify-center rounded-md bg-primary text-white font-semibold text-xs">
              NA
            </div>
            <span v-if="!collapsed" class="truncate text-sm font-semibold text-default">
              Noa.Atlas
            </span>
          </div>
          <!-- colorMode.value 在 SSR 与客户端首帧可能不一致，仅在客户端渲染以避免水合警告；fallback 占位保持布局 -->
          <ClientOnly>
            <UButton
              v-if="!collapsed"
              size="xs"
              color="neutral"
              variant="ghost"
              :icon="colorMode.value === 'dark' ? 'i-lucide-sun' : 'i-lucide-moon'"
              aria-label="切换明暗主题"
              @click="colorMode.preference = colorMode.value === 'dark' ? 'light' : 'dark'"
            />
            <template #fallback>
              <!-- 占位按钮：尺寸与真实按钮一致但不可见，避免主题图标闪烁与布局跳动 -->
              <UButton
                v-if="!collapsed"
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-moon"
                disabled
                aria-hidden="true"
                class="opacity-0 pointer-events-none"
              />
            </template>
          </ClientOnly>
        </div>
      </template>

      <template #default="{ collapsed }">
        <div class="space-y-4">
          <div class="space-y-0.5">
            <UButton
              block
              :color="scopeMode === 'all' ? 'primary' : 'neutral'"
              :variant="scopeMode === 'all' ? 'soft' : 'ghost'"
              size="sm"
              icon="i-lucide-layers"
              :label="collapsed ? undefined : '全部任务'"
              class="justify-start"
              @click="selectScope('all')"
            />
            <UButton
              block
              :color="scopeMode === 'ready' ? 'primary' : 'neutral'"
              :variant="scopeMode === 'ready' ? 'soft' : 'ghost'"
              size="sm"
              icon="i-lucide-zap"
              :label="collapsed ? undefined : '可推进 (Ready)'"
              class="justify-start"
              @click="selectScope('ready')"
            />
            <UButton
              v-if="implicitProjects.length > 0"
              block
              :color="scopeMode === 'implicit' ? 'primary' : 'neutral'"
              :variant="scopeMode === 'implicit' ? 'soft' : 'ghost'"
              size="sm"
              icon="i-lucide-sticky-note"
              :label="collapsed ? undefined : '个人速记'"
              class="justify-start"
              @click="selectScope('implicit')"
            />
          </div>

          <div v-if="!collapsed && savedViews.length > 0" class="space-y-1">
            <div class="px-2 text-[11px] font-medium uppercase tracking-wider text-muted">
              已保存视图
            </div>
            <!-- 每行：视图按钮 + hover 可见的删除按钮（首次点击进入“确认删除”，再次点击执行） -->
            <div v-for="v in savedViews" :key="v.id" class="group flex items-center gap-0.5">
              <UButton
                block
                :color="scopeMode === 'view' && activeViewId === v.id ? 'primary' : 'neutral'"
                :variant="scopeMode === 'view' && activeViewId === v.id ? 'soft' : 'ghost'"
                size="xs"
                icon="i-lucide-bookmark"
                :label="v.name"
                class="flex-1 justify-start"
                @click="applySavedView(v)"
              />
              <UButton
                v-if="pendingDeleteViewId === v.id"
                size="xs"
                color="error"
                variant="soft"
                icon="i-lucide-trash-2"
                label="确认删除"
                class="shrink-0"
                :aria-label="`确认删除视图 ${v.name}`"
                @click.stop="handleDeleteView(v)"
              />
              <UButton
                v-else
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-trash-2"
                class="shrink-0 opacity-0 group-hover:opacity-100 focus-visible:opacity-100 transition-opacity"
                :aria-label="`删除视图 ${v.name}`"
                @click.stop="requestDeleteView(v)"
              />
            </div>
          </div>

          <div v-if="!collapsed" class="space-y-1">
            <div class="flex items-center justify-between px-2">
              <span class="text-[11px] font-medium uppercase tracking-wider text-muted">Cycles</span>
              <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-plus" aria-label="新建 Cycle" @click="cycleModalOpen = true" />
            </div>
            <UButton
              v-for="c in cycles"
              :key="c.id"
              block
              :color="scopeMode === 'cycle' && activeCycleId === c.id ? 'primary' : 'neutral'"
              :variant="scopeMode === 'cycle' && activeCycleId === c.id ? 'soft' : 'ghost'"
              size="xs"
              icon="i-lucide-orbit"
              class="justify-between"
              @click="selectScope('cycle', c.id)"
            >
              <span class="truncate">{{ c.name }}</span>
              <span class="font-mono text-[11px] text-muted">{{ c.closedCount }}/{{ c.taskCount }}</span>
            </UButton>
          </div>

          <div v-if="!collapsed" class="space-y-1">
            <div class="flex items-center justify-between px-2">
              <span class="text-[11px] font-medium uppercase tracking-wider text-muted">项目树</span>
              <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-plus" aria-label="新建项目" @click="openCreateProject" />
            </div>
            <div v-for="proj in formalProjects" :key="proj.id" class="group flex items-center gap-0.5">
              <UButton
                block
                :color="scopeMode === 'project' && activeProjectId === proj.id ? 'primary' : 'neutral'"
                :variant="scopeMode === 'project' && activeProjectId === proj.id ? 'soft' : 'ghost'"
                size="xs"
                class="flex-1 justify-start"
                :style="{ paddingLeft: `${8 + proj.depth * 14}px` }"
                @click="selectScope('project', proj.id)"
              >
                <UIcon :name="proj.depth > 0 ? 'i-lucide-corner-down-right' : 'i-lucide-folder-kanban'" class="size-3.5 shrink-0 text-muted" />
                <span class="truncate">{{ proj.keyPrefix ? `${proj.keyPrefix} · ` : '' }}{{ proj.name }}</span>
                <span class="ml-auto font-mono text-[11px] text-muted">{{ proj.taskCount }}</span>
              </UButton>
              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-sliders-horizontal"
                class="opacity-0 group-hover:opacity-100 transition-opacity shrink-0"
                aria-label="项目设置"
                @click.stop="openEditProject(proj)"
              />
            </div>

            <div v-if="implicitProjects.length > 0" class="pt-2 space-y-0.5">
              <div class="px-2 text-[11px] font-medium uppercase tracking-wider text-muted">
                速记本
              </div>
              <div v-for="proj in implicitProjects" :key="proj.id" class="group flex items-center gap-0.5">
                <UButton
                  block
                  :color="scopeMode === 'project' && activeProjectId === proj.id ? 'primary' : 'neutral'"
                  :variant="scopeMode === 'project' && activeProjectId === proj.id ? 'soft' : 'ghost'"
                  size="xs"
                  icon="i-lucide-notebook-pen"
                  class="flex-1 justify-between"
                  @click="selectScope('project', proj.id)"
                >
                  <span class="truncate">{{ proj.name }}</span>
                  <span class="font-mono text-[11px] text-muted">{{ proj.taskCount }}</span>
                </UButton>
                <UButton
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-sliders-horizontal"
                  class="opacity-0 group-hover:opacity-100 transition-opacity shrink-0"
                  aria-label="速记本设置"
                  @click.stop="openEditProject(proj)"
                />
              </div>
            </div>
          </div>
        </div>
      </template>

      <template #footer="{ collapsed }">
        <div v-if="!collapsed && me" class="w-full space-y-1">
          <div class="text-[11px] text-muted px-1">当前视角</div>
          <USelect
            :model-value="me.principalId"
            :items="principalSwitchItems"
            size="xs"
            class="w-full"
            @update:model-value="switchPrincipal"
          />
        </div>
      </template>
    </UDashboardSidebar>

    <UDashboardPanel>
      <template #header>
        <UDashboardNavbar :title="currentHeading">
          <!--
            断点协调：UDashboardSidebar 常驻侧栏为 lg+，而工作台/工具栏为 md+。
            < lg 时用 SidebarToggle 以抽屉方式打开侧栏（md–lg 区间不再出现“无入口”）；
            lg+ 时 SidebarToggle 自带 lg:hidden、SidebarCollapse 自带 hidden lg:flex，二者互斥显示。
          -->
          <template #leading>
            <UDashboardSidebarToggle class="lg:hidden" />
            <UDashboardSidebarCollapse class="hidden lg:flex" />
          </template>

          <template #right>
            <div class="flex items-center gap-2">
              <UInput
                v-model="searchText"
                icon="i-lucide-search"
                size="xs"
                placeholder="搜索 #编号或关键词"
                class="w-36 sm:w-52"
              />

              <div class="hidden md:flex items-center rounded-md border border-default bg-elevated/40 p-0.5">
                <UButton
                  size="xs"
                  :color="desktopMode === 'list' ? 'primary' : 'neutral'"
                  :variant="desktopMode === 'list' ? 'soft' : 'ghost'"
                  icon="i-lucide-list"
                  label="列表"
                  @click="desktopMode = 'list'"
                />
                <UButton
                  size="xs"
                  :color="desktopMode === 'board' ? 'primary' : 'neutral'"
                  :variant="desktopMode === 'board' ? 'soft' : 'ghost'"
                  icon="i-lucide-kanban"
                  label="看板"
                  @click="desktopMode = 'board'"
                />
                <UButton
                  size="xs"
                  :color="desktopMode === 'swimlane' ? 'primary' : 'neutral'"
                  :variant="desktopMode === 'swimlane' ? 'soft' : 'ghost'"
                  icon="i-lucide-rows-3"
                  label="泳道"
                  @click="desktopMode = 'swimlane'"
                />
                <UButton
                  size="xs"
                  :color="desktopMode === 'starmap' ? 'primary' : 'neutral'"
                  :variant="desktopMode === 'starmap' ? 'soft' : 'ghost'"
                  icon="i-lucide-sparkles"
                  label="星图"
                  @click="desktopMode = 'starmap'"
                />
              </div>

              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-refresh-cw"
                :loading="loading"
                aria-label="刷新列表"
                @click="refreshAll"
              />
            </div>
          </template>
        </UDashboardNavbar>

        <UDashboardToolbar class="hidden md:flex flex-wrap gap-2">
          <template #left>
            <form class="flex items-center gap-1.5 min-w-0 flex-1" @submit.prevent="applyJql">
              <UInput
                v-model="jqlInput"
                icon="i-lucide-terminal"
                size="xs"
                placeholder="JQL 查询，如: category != Closed AND isReady()"
                class="w-72 lg:w-96 font-mono"
              />
              <UButton type="submit" size="xs" color="neutral" variant="soft" label="筛选" />
              <UButton v-if="appliedJql" size="xs" color="neutral" variant="ghost" label="清空" @click="clearJql" />
              <UButton
                v-if="appliedJql"
                size="xs"
                color="primary"
                variant="ghost"
                icon="i-lucide-bookmark-plus"
                label="存为视图"
                @click="saveViewModalOpen = true"
              />
            </form>
          </template>

          <template #right>
            <div v-if="desktopMode === 'board' || desktopMode === 'swimlane'" class="flex items-center gap-2">
              <USelect
                v-model="columnAxis"
                :items="[
                  { label: '列轴: 阶段分类', value: 'category' },
                  ...(activeProject ? [{ label: '列轴: 工作流状态', value: 'state' }] : []),
                  { label: '列轴: 优先级', value: 'priority' }
                ]"
                size="xs"
                class="w-36"
              />
              <USelect
                v-if="desktopMode === 'swimlane'"
                v-model="swimlaneAxis"
                :items="[
                  { label: '泳道: 按项目', value: 'project' },
                  { label: '泳道: 按负责人', value: 'assignee' },
                  { label: '泳道: 按优先级', value: 'priority' }
                ]"
                size="xs"
                class="w-36"
              />
            </div>

            <div v-else-if="activeProject" class="flex items-center gap-1.5 text-xs text-muted">
              <span>工作流：{{ activeProject.effectiveWorkflow.name }}</span>
            </div>
          </template>
        </UDashboardToolbar>
      </template>

      <template #body>
        <div class="space-y-3">
          <UAlert
            v-if="jqlError"
            color="error"
            variant="subtle"
            :title="jqlError"
            icon="i-lucide-alert-circle"
          />

          <QuickCaptureBar
            :projects="projects"
            :default-project-id="activeProjectId"
            :active-cycle-id="activeCycleId"
            :submitting="captureSubmitting"
            @submit="handleQuickCapture"
          />

          <!-- 移动端 (< md) 严格克制：仅展示快速录入 + 素净列表 -->
          <div class="md:hidden">
            <TaskListView
              :tasks="tasks"
              :loading="loading"
              :show-project-badge="!activeProjectId"
              @select="openTaskDetail($event.id)"
              @toggle-complete="handleToggleComplete"
            />
          </div>

          <!-- 桌面端 (md+) 全功能正交工作台 -->
          <div class="hidden md:block">
            <TaskListView
              v-if="desktopMode === 'list'"
              :tasks="tasks"
              :loading="loading"
              :show-project-badge="!activeProjectId"
              @select="openTaskDetail($event.id)"
              @toggle-complete="handleToggleComplete"
            />

            <TaskBoardView
              v-else-if="desktopMode === 'board' || desktopMode === 'swimlane'"
              :tasks="tasks"
              :projects="projects"
              :active-project="activeProject"
              :column-axis="effectiveColumnAxis"
              :swimlane-axis="effectiveSwimlaneAxis"
              @select="openTaskDetail($event.id)"
              @move-task="handleMoveTask"
              @toggle-complete="handleToggleComplete"
            />

            <StarMapCanvas
              v-else-if="desktopMode === 'starmap'"
              :graph="starMap"
              :loading="loading"
              @select-node="openTaskDetail"
            />
          </div>
        </div>
      </template>
    </UDashboardPanel>

    <TaskDetailSlideover
      v-model:open="detailOpen"
      :task="activeTaskDetail"
      :projects="projects"
      :principals="principals"
      :cycles="cycles"
      :all-tasks="tasks"
      @patch="patchTaskDetail"
      @delete="deleteTaskDetail"
      @comment="commentTaskDetail"
      @add-child="addChildTask"
      @add-link="addTaskLink"
      @remove-link="removeTaskLink"
      @toggle-cycle="toggleTaskCycle"
      @navigate-task="openTaskDetail"
    />

    <ProjectModal
      v-model:open="projectModalOpen"
      :mode="projectModalMode"
      :project="editingProject"
      :projects="projects"
      :workflows="workflows"
      :principals="principals"
      :acl-entries="editingProjectAcl"
      :submitting="projectSubmitting"
      @create="handleCreateProject"
      @update="handleUpdateProject"
      @upsert-acl="handleUpsertAcl"
      @delete-acl="handleDeleteAcl"
    />

    <CycleModal
      v-model:open="cycleModalOpen"
      :submitting="cycleSubmitting"
      @create="handleCreateCycle"
    />

    <UModal v-model:open="saveViewModalOpen" title="保存当前 JQL 视图">
      <template #body>
        <form class="space-y-4" @submit.prevent="submitSaveView">
          <UFormField label="视图名称" required>
            <UInput v-model="saveViewName" placeholder="例如：高优阻塞清理" class="w-full" />
          </UFormField>
          <div class="rounded bg-elevated px-3 py-2 font-mono text-xs text-muted">
            {{ appliedJql }}
          </div>
          <div class="flex justify-end gap-2">
            <UButton color="neutral" variant="ghost" label="取消" @click="saveViewModalOpen = false" />
            <UButton type="submit" color="primary" label="保存视图" :disabled="!saveViewName.trim()" />
          </div>
        </form>
      </template>
    </UModal>
  </UDashboardGroup>
</template>
