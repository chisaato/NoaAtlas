<script setup lang="ts">
import {
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type AclRole,
  type ProjectAclItem,
  type ProjectItem,
  type ProjectVisibility,
  type SavedViewItem,
  type TaskDetail,
  type TaskItem,
  type TaskLinkDirection,
  type TaskPriority,
  type WorkspaceItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'

const route = useRoute()
const router = useRouter()
const toast = useToast()
const api = useAtlasApi()
const ws = useAtlasWorkspace()

const taskIdParam = computed(() => String(route.params.id ?? ''))

const task = ref<TaskDetail | null>(null)
const linkCandidates = ref<TaskItem[]>([])
const loading = ref(true)
const loadError = ref<string | null>(null)

// 弹窗状态（侧栏触发的新建任务/项目/Cycle/View 在详情页同样可用）
const createTaskOpen = ref(false)
const saveState = ref<'idle' | 'saving' | 'saved' | 'error'>('idle')
let saveResetTimer: ReturnType<typeof setTimeout> | null = null
const { openComposer } = useTaskComposer()

function openCreateTask() {
  openComposer({
    modalOpen: createTaskOpen,
    projectId: task.value?.projectId ?? ws.activeProject.value?.id,
    cycleId: ws.activeCycle.value?.id
  })
}

onBeforeUnmount(() => {
  if (saveResetTimer) clearTimeout(saveResetTimer)
})
const createTaskSubmitting = ref(false)
const createViewOpen = ref(false)
const createViewSubmitting = ref(false)
const createViewError = ref<string | null>(null)
const cycleModalOpen = ref(false)
const cycleSubmitting = ref(false)
const projectModalOpen = ref(false)
const projectModalMode = ref<'create' | 'edit'>('create')
const editingProject = ref<ProjectItem | null>(null)
const editingProjectAcl = ref<ProjectAclItem[]>([])
const projectSubmitting = ref(false)
const workspaceModalOpen = ref(false)
const workspaceModalMode = ref<'create' | 'manage'>('create')

const backLabel = computed(() => {
  if (ws.scopeKind.value === 'cycle' && ws.activeCycle.value) return ws.activeCycle.value.name
  if (ws.activeProject.value) return ws.activeProject.value.name
  if (task.value?.projectName) return task.value.projectName
  return '返回列表'
})

useHead({
  title: () => (task.value ? `${task.value.displayKey} ${task.value.title} · Noa.Atlas` : '任务详情 · Noa.Atlas')
})

async function syncCanonicalRoute(detail: TaskDetail) {
  const canonical = getTaskRouteKey(detail)
  if (canonical && taskIdParam.value !== canonical) {
    await router.replace(`/tasks/${encodeURIComponent(canonical)}`)
  }
}

async function loadTask() {
  if (!taskIdParam.value) return
  loading.value = true
  loadError.value = null
  try {
    if (!ws.meta.value.loaded) {
      await ws.refreshMetadata()
    }
    const detail = await api.getTask(taskIdParam.value)
    task.value = detail
    await syncCanonicalRoute(detail)
    // 候选连线列表仅拉取当前任务所属项目子树，避免全表扫描
    linkCandidates.value = await api.listTasks({
      projectId: detail.projectId,
      includeSubtree: true
    })
  } catch (err) {
    if (err instanceof Error && 'status' in err && (err as { status: number }).status === 401) {
      await router.replace(`/login?redirect=${encodeURIComponent(route.fullPath)}`)
      return
    }
    if (err instanceof Error && err.name === 'AuthTransientError') {
      loadError.value = err.message
      return
    }
    task.value = null
    loadError.value = err instanceof Error ? err.message : '读取任务失败'
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadTask()
})

watch(taskIdParam, (nextParam) => {
  // 路由规范化 replace（如 UUID -> ATLAS-1 或改短 ID）不触发重复拉取与骨架屏闪烁
  if (task.value && getTaskRouteKey(task.value).toUpperCase() === nextParam.toUpperCase()) {
    return
  }
  void loadTask()
})

function goBackToWorkspace() {
  if (!ws.scopeId.value && task.value?.projectId) {
    ws.selectScope('project', task.value.projectId)
  }
  void router.push('/')
}

function handleSelectScope(kind: ScopeKind, id: string) {
  ws.selectScope(kind, id, { resetDisplayToList: true })
  void router.push('/')
}

function handleOpenIssues() {
  ws.displayMode.value = 'list'
  void router.push('/')
}

function handleToggleView(v: SavedViewItem) {
  ws.toggleViewFilter(v)
  void router.push('/')
}

async function handleDeleteView(v: SavedViewItem) {
  try {
    await api.deleteView(v.id)
    await ws.refreshMetadata()
    toast.add({ title: '已删除视图', description: v.name, color: 'neutral' })
  } catch (err) {
    toast.add({ title: '删除视图失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handlePatch(idOrKey: string, payload: Record<string, unknown>, done?: (ok: boolean) => void) {
  if (saveResetTimer) clearTimeout(saveResetTimer)
  saveState.value = 'saving'
  try {
    const updated = await api.updateTask(idOrKey, payload)
    task.value = updated
    saveState.value = 'saved'
    done?.(true)
    saveResetTimer = setTimeout(() => {
      if (saveState.value === 'saved') saveState.value = 'idle'
    }, 2000)
    await syncCanonicalRoute(updated)
    await ws.refreshMetadata()
  } catch (err) {
    saveState.value = 'error'
    done?.(false)
    toast.add({ title: '更新失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleDelete(idOrKey: string) {
  try {
    await api.deleteTask(idOrKey)
    toast.add({ title: '任务已删除', color: 'neutral' })
    await ws.refreshMetadata()
    void router.push('/')
  } catch (err) {
    toast.add({ title: '删除失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleComment(idOrKey: string, contentMd: string) {
  try {
    await api.addComment(idOrKey, contentMd)
    task.value = await api.getTask(idOrKey)
  } catch (err) {
    toast.add({ title: '发送失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleAddChild(parentId: string, projectId: string, title: string) {
  try {
    await api.createTask({ projectId, parentTaskId: parentId, title })
    task.value = await api.getTask(parentId)
    await ws.refreshMetadata()
  } catch (err) {
    toast.add({ title: '添加子任务失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleAddLink(
  sourceKey: string,
  targetKey: string,
  options: { linkTypeKey: string; direction: TaskLinkDirection },
  done: (ok: boolean) => void
) {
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

function handleNavigateTask(idOrKey: string) {
  void router.push(`/tasks/${encodeURIComponent(normalizeTaskRouteParam(idOrKey))}`)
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
    await ws.refreshMetadata()
    if (payload.continuousAdd) {
      toast.add({
        title: `已创建 ${created.displayKey}`,
        description: created.title,
        color: 'success',
        actions: [{
          label: '打开',
          onClick: () => { void router.push(`/tasks/${encodeURIComponent(targetKey)}`) }
        }]
      })
      return
    }
    createTaskOpen.value = false
    toast.add({ title: `已创建 ${created.displayKey}`, description: created.title, color: 'success' })
    void router.push(`/tasks/${encodeURIComponent(targetKey)}`)
  } catch (err) {
    done(false)
    toast.add({ title: '创建任务失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    createTaskSubmitting.value = false
  }
}

async function handleCreateView(payload: { name: string; jql: string }) {
  createViewSubmitting.value = true
  createViewError.value = null
  try {
    if (payload.jql) {
      const check = await api.validateJql(payload.jql)
      if (!check.valid) {
        createViewError.value = check.error || 'JQL 语法有误'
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
    ws.toggleViewFilter(created)
    void router.push('/')
  } catch (err) {
    createViewError.value = err instanceof Error ? err.message : '保存视图失败'
  } finally {
    createViewSubmitting.value = false
  }
}

async function handleCreateCycle(payload: { name: string; goal?: string; isActive: boolean }) {
  cycleSubmitting.value = true
  try {
    const created = await api.createCycle(payload)
    cycleModalOpen.value = false
    await ws.refreshMetadata()
    ws.selectScope('cycle', created.id, { resetDisplayToList: true })
    void router.push('/')
  } catch (err) {
    toast.add({ title: '创建 Cycle 失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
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
    await ws.refreshMetadata()
    ws.selectScope('project', created.id, { resetDisplayToList: true })
    void router.push('/')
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
    await ws.refreshMetadata()
  } catch (err) {
    toast.add({ title: '保存项目失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    projectSubmitting.value = false
  }
}

async function handleUpsertAcl(projectId: string, principalId: string, role: AclRole) {
  try {
    await api.upsertProjectAcl(projectId, { principalId, role })
    editingProjectAcl.value = await api.listProjectAcl(projectId)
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

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  await ws.refreshMetadata()
  await loadTask()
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
    await router.push('/')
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
  await ws.refreshMetadata()
  await router.push('/')
}
</script>

<template>
  <UDashboardGroup storage-key="noa-atlas-v2" unit="rem">
    <WorkspaceSidebar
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
      in-detail-page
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
      @open-create-view="createViewOpen = true"
      @switch-principal="handleSwitchPrincipal"
    />

    <UDashboardPanel>
      <div v-if="loading" class="p-8 max-w-4xl mx-auto space-y-4">
        <USkeleton class="h-6 w-40" />
        <USkeleton class="h-9 w-3/4" />
        <USkeleton class="h-44 w-full" />
      </div>

      <div v-else-if="loadError || !task" class="flex flex-1 flex-col items-center justify-center gap-3 p-8 text-center">
        <UIcon name="i-lucide-file-x" class="size-8 text-muted" />
        <div class="text-sm font-medium text-default">{{ loadError || '未找到该任务' }}</div>
        <UButton size="xs" color="neutral" variant="soft" icon="i-lucide-arrow-left" label="返回工作台" @click="goBackToWorkspace" />
      </div>

      <TaskDetailView
        v-else
        :task="task"
        :back-label="backLabel"
        :projects="ws.meta.value.projects"
        :principals="ws.meta.value.principals"
        :cycles="ws.meta.value.cycles"
        :link-candidates="linkCandidates"
        :link-types="ws.meta.value.linkTypes"
        :save-state="saveState"
        @back="goBackToWorkspace"
        @patch="handlePatch"
        @delete="handleDelete"
        @comment="handleComment"
        @add-child="handleAddChild"
        @add-link="handleAddLink"
        @remove-link="handleRemoveLink"
        @toggle-cycle="handleToggleCycle"
        @navigate-task="handleNavigateTask"
      />
    </UDashboardPanel>

    <CreateTaskModal
      v-model:open="createTaskOpen"
      :projects="ws.meta.value.projects"
      :cycles="ws.meta.value.cycles"
      :default-project-id="task?.projectId ?? ws.activeProject.value?.id"
      :default-cycle-id="ws.activeCycle.value?.id"
      :submitting="createTaskSubmitting"
      @create="handleCreateTask"
    />

    <CreateViewModal
      v-model:open="createViewOpen"
      :submitting="createViewSubmitting"
      :error-message="createViewError"
      @create="handleCreateView"
    />

    <CycleModal
      v-model:open="cycleModalOpen"
      :submitting="cycleSubmitting"
      @create="handleCreateCycle"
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
