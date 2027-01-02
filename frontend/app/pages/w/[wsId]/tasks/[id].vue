<script setup lang="ts">
import {
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type SavedViewItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'
import { getWorkspacePath, getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const { openComposer } = useTaskComposer()
const { routeWsId, syncRouteWorkspace } = useRouteWorkspaceSync()

const taskIdParam = computed(() => String(route.params.id ?? ''))

const {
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
} = useTaskDetailSession(taskIdParam)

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
  navigateHomeOnScopeChange: true,
  onViewCreated: (created) => ws.toggleViewFilter(created)
})

function openCreateTask() {
  openComposer({
    modalOpen: createTaskOpen,
    projectId: task.value?.projectId ?? ws.activeProject.value?.id,
    cycleId: ws.activeCycle.value?.id
  })
}

const backLabel = computed(() => {
  if (ws.scopeKind.value === 'cycle' && ws.activeCycle.value) return ws.activeCycle.value.name
  if (ws.activeProject.value) return ws.activeProject.value.name
  if (task.value?.projectName) return task.value.projectName
  return '返回列表'
})

useHead({
  title: () => (task.value ? `${task.value.displayKey} ${task.value.title} · Noa.Atlas` : '任务详情 · Noa.Atlas')
})

function handleDetailRevalidate() {
  if (document.visibilityState === 'hidden') return
  if (!navigator.onLine) return
  void loadTask()
}

onMounted(async () => {
  window.addEventListener('online', handleDetailRevalidate)
  document.addEventListener('visibilitychange', handleDetailRevalidate)
  if (routeWsId.value) {
    await syncRouteWorkspace(routeWsId.value)
  }
  void loadTask()
})

onUnmounted(() => {
  window.removeEventListener('online', handleDetailRevalidate)
  document.removeEventListener('visibilitychange', handleDetailRevalidate)
})

watch(taskIdParam, (nextParam) => {
  // 路由规范化 replace（如 UUID -> ATLAS-1 或改短 ID）不触发重复拉取与骨架屏闪烁
  if (task.value && getTaskRouteKey(task.value).toUpperCase() === nextParam.toUpperCase()) {
    return
  }
  void loadTask()
})

function getHomePath(): string {
  const wsId = task.value?.workspaceId ?? routeWsId.value ?? ws.activeWorkspaceId.value
  return wsId ? getWorkspacePath(wsId) : '/'
}

function goBackToWorkspace() {
  if (!ws.scopeId.value && task.value?.projectId) {
    ws.selectScope('project', task.value.projectId)
  }
  void router.push(getHomePath())
}

function handleSelectScope(kind: ScopeKind, id: string) {
  ws.selectScope(kind, id, { resetDisplayToList: true })
  void router.push(getHomePath())
}

function handleOpenIssues() {
  ws.displayMode.value = 'list'
  void router.push(getHomePath())
}

function handleToggleView(v: SavedViewItem) {
  ws.toggleViewFilter(v)
  void router.push(getHomePath())
}

function handleNavigateTask(idOrKey: string) {
  const wsId = task.value?.workspaceId ?? routeWsId.value ?? ws.activeWorkspaceId.value
  const key = normalizeTaskRouteParam(idOrKey)
  void router.push(wsId ? getWorkspaceTaskPath(wsId, key) : `/tasks/${encodeURIComponent(key)}`)
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  await ws.refreshMetadata()
  await loadTask()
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

    <UDashboardPanel>
      <TaskDetailSkeleton
        v-if="loading"
        :back-label="backLabel"
        @back="goBackToWorkspace"
      />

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
        :available-labels="projectLabels"
        :save-state="saveState"
        :detail-pending="detailPending"
        :server-reset-seq="serverResetSeq"
        :loading-more-activities="loadingMoreActivities"
        :load-more-activities-error="loadMoreActivitiesError"
        @back="goBackToWorkspace"
        @patch="handlePatch"
        @delete="handleDelete"
        @comment="handleComment"
        @add-child="handleAddChild"
        @add-link="handleAddLink"
        @remove-link="handleRemoveLink"
        @toggle-cycle="handleToggleCycle"
        @navigate-task="handleNavigateTask"
        @load-more-activities="handleLoadMoreActivities"
      />
    </UDashboardPanel>

    <LazyCreateTaskModal
      v-if="createTaskOpen"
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
