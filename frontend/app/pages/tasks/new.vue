<script setup lang="ts">
import {
  getTaskRouteKey,
  type AclRole,
  type CycleItem,
  type ProjectAclItem,
  type ProjectItem,
  type ProjectVisibility,
  type SavedViewItem,
  type WorkspaceItem
} from '~/types/atlas'
import type { CreateTaskPayload } from '~/composables/useTaskComposer'
import { AtlasApiError } from '~/utils/authClient'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()
const { initDraft, consumePreserveFlag } = useTaskComposer()

const composerRef = ref<{ focusTitle: () => void } | null>(null)
const submitting = ref(false)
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

onMounted(async () => {
  if (!ws.meta.value.loaded) {
    try {
      await ws.refreshMetadata()
    } catch (err) {
      if (err instanceof AtlasApiError && err.status === 401) {
        await router.replace(`/login?redirect=${encodeURIComponent(route.fullPath)}`)
        return
      }
      toast.add({
        title: '加载工作区失败',
        description: err instanceof Error ? err.message : '请稍后重试',
        color: 'error'
      })
    }
  }

  const keepExisting = consumePreserveFlag()
  const qProjectId = typeof route.query.projectId === 'string' ? route.query.projectId : undefined
  const qCycleId = typeof route.query.cycleId === 'string' ? route.query.cycleId : undefined
  const fallbackProjectId = qProjectId
    ?? (ws.scopeKind.value === 'project' ? ws.scopeId.value : undefined)
    ?? ws.meta.value.projects.find(p => !p.isImplicit)?.id
    ?? ws.meta.value.projects[0]?.id

  initDraft({
    projectId: fallbackProjectId,
    cycleId: qCycleId ?? (ws.scopeKind.value === 'cycle' ? ws.scopeId.value : undefined),
    keepExisting
  })
})

function handleBack() {
  if (window.history.length > 1) {
    router.back()
    return
  }
  void router.push('/')
}

function handleOpenCreateTask() {
  composerRef.value?.focusTitle()
}

async function handleCreateTask(payload: CreateTaskPayload, done: (ok: boolean) => void) {
  submitting.value = true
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
          onClick: () => {
            void router.push(`/tasks/${encodeURIComponent(targetKey)}`)
          }
        }]
      })
      return
    }

    toast.add({
      title: `已创建 ${created.displayKey}`,
      description: created.title,
      color: 'success'
    })
    void router.push(`/tasks/${encodeURIComponent(targetKey)}`)
  } catch (err) {
    done(false)
    toast.add({
      title: '创建任务失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    submitting.value = false
  }
}

function handleSelectScope(kind: 'project' | 'cycle', id: string) {
  ws.selectScope(kind, id, { resetDisplayToList: true })
  void router.push('/')
}

function handleOpenIssues() {
  ws.displayMode.value = 'list'
  void router.push('/')
}

function handleToggleView(view: SavedViewItem) {
  ws.toggleViewFilter(view)
  void router.push('/')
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

async function handleDeleteView(view: SavedViewItem) {
  try {
    await api.deleteView(view.id)
    await ws.refreshMetadata()
  } catch (err) {
    toast.add({ title: '删除视图失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  await ws.refreshMetadata()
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

const projects = computed<ProjectItem[]>(() => ws.meta.value.projects)
const cycles = computed<CycleItem[]>(() => ws.meta.value.cycles)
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
      :cycles="cycles"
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
      @open-create-task="handleOpenCreateTask"
      @open-create-project="openCreateProject"
      @open-edit-project="openEditProject"
      @open-create-cycle="cycleModalOpen = true"
      @open-create-view="createViewOpen = true"
      @switch-principal="handleSwitchPrincipal"
    />

    <UDashboardPanel id="task-new" :ui="{ body: 'p-0 flex flex-col min-h-0' }">
      <template #body>
        <div class="flex h-full min-h-0 flex-col bg-default">
          <header class="sticky top-0 z-10 shrink-0 border-b border-default bg-default/90 pt-safe backdrop-blur-sm">
            <div class="flex h-12 items-center justify-between gap-2 px-3 sm:px-4">
              <div class="flex items-center gap-1.5 min-w-0">
                <UDashboardSidebarToggle class="lg:hidden shrink-0" />
                <UDashboardSidebarCollapse class="hidden lg:flex shrink-0" />
                <UButton
                  size="sm"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-arrow-left"
                  aria-label="返回"
                  @click="handleBack"
                >
                  <span class="hidden sm:inline">返回</span>
                </UButton>
                <span class="text-sm text-muted shrink-0">/</span>
                <span class="text-sm font-medium text-default truncate">新建任务</span>
              </div>
            </div>
          </header>

          <div class="flex-1 min-h-0">
            <TaskComposer
              ref="composerRef"
              :projects="projects"
              :cycles="cycles"
              :submitting="submitting"
              variant="page"
              @create="handleCreateTask"
              @cancel="handleBack"
            />
          </div>
        </div>
      </template>
    </UDashboardPanel>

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
