<script setup lang="ts">
import {
  PROJECT_VISIBILITY_META,
  type ProjectItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'
import { handleAuthPageError } from '~/utils/authError'
import { getProjectSettingsPath } from '~/utils/settingsNav'
import { getWorkspacePath } from '~/utils/workspaceRoutes'

type ProjectFilterTab = 'all' | 'starred' | 'root'

const route = useRoute()
const router = useRouter()
const toast = useToast()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const { openComposer } = useTaskComposer()
const { routeWsId, syncRouteWorkspace } = useRouteWorkspaceSync({
  onError: (err) => {
    if (!ws.meta.value.loaded) {
      toast.add({
        title: '加载项目目录失败',
        description: err instanceof Error ? err.message : '请稍后重试',
        color: 'error'
      })
    }
  }
})
const isGuestWorkspace = computed(() => ws.activeWorkspace.value?.myRole === 'Guest')

const mobileSidebarOpen = ref(false)
const searchText = ref('')
const activeTab = ref<ProjectFilterTab>('all')

useHead({ title: '项目目录 · Noa.Atlas' })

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
} = useWorkspaceMutations({ navigateHomeOnScopeChange: true })

async function init() {
  if (routeWsId.value) {
    await syncRouteWorkspace(routeWsId.value)
    return
  }
  try {
    await ws.hydrateCachedMetadata()
    await ws.refreshMetadata()
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    if (!ws.meta.value.loaded) {
      toast.add({
        title: '加载项目目录失败',
        description: err instanceof Error ? err.message : '请稍后重试',
        color: 'error'
      })
    }
  }
}

watch(routeWsId, (nextWsId, prevWsId) => {
  if (nextWsId && nextWsId !== prevWsId) {
    void syncRouteWorkspace(nextWsId)
  }
})

onMounted(() => {
  void init()
})

const hasSearch = computed(() => Boolean(searchText.value.trim()))

const filteredProjects = computed(() => {
  const q = searchText.value.trim().toLowerCase()
  return ws.formalProjects.value.filter((p) => {
    if (activeTab.value === 'starred' && !p.isStarred) return false
    if (activeTab.value === 'root' && p.parentId) return false
    if (!q) return true
    return (
      p.name.toLowerCase().includes(q)
      || (p.keyPrefix ?? '').toLowerCase().includes(q)
      || (p.description ?? '').toLowerCase().includes(q)
    )
  })
})

const starredCount = computed(() =>
  ws.formalProjects.value.filter(p => Boolean(p.isStarred)).length
)

function getHomePath(): string {
  const wsId = routeWsId.value ?? ws.activeWorkspaceId.value
  return wsId ? getWorkspacePath(wsId) : '/'
}

function enterProject(project: ProjectItem) {
  ws.selectScope('project', project.id, { resetDisplayToList: true })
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

function handleToggleView(view: Parameters<typeof ws.toggleViewFilter>[0]) {
  ws.toggleViewFilter(view)
  void router.push(getHomePath())
}

function openCreateTask() {
  openComposer({
    modalOpen: createTaskOpen,
    projectId: ws.activeProject.value?.id,
    cycleId: ws.activeCycle.value?.id
  })
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  await ws.refreshMetadata({ force: true })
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
      active-section="projects"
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

    <UDashboardPanel id="atlas-projects-panel" :ui="{ body: 'p-0 flex flex-col min-h-0' }">
      <template #body>
        <div class="flex h-full min-h-0 flex-col bg-default">
          <header class="sticky top-0 z-10 shrink-0 border-b border-default bg-default/90 pt-safe backdrop-blur-sm">
            <div class="flex h-12 items-center justify-between gap-2 px-3 sm:px-4">
              <div class="flex min-w-0 items-center gap-2">
                <UDashboardSidebarToggle class="lg:hidden shrink-0" />
                <UDashboardSidebarCollapse class="hidden lg:flex shrink-0" />
                <UIcon name="i-lucide-folder-kanban" class="size-4 shrink-0 text-muted" />
                <h1 class="truncate text-sm font-semibold text-default">项目目录</h1>
                <span class="font-mono text-xs text-muted tabular-nums shrink-0">
                  {{ filteredProjects.length }} / {{ ws.formalProjects.value.length }}
                </span>
              </div>
              <UButton
                v-if="!isGuestWorkspace"
                size="sm"
                color="primary"
                icon="i-lucide-plus"
                label="新建项目"
                @click="openCreateProject"
              />
            </div>
          </header>

          <div class="border-b border-default bg-elevated/25 px-3 py-2 sm:px-4">
            <div class="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
              <div class="flex flex-wrap items-center gap-1.5">
                <UButton
                  size="xs"
                  :color="activeTab === 'all' ? 'primary' : 'neutral'"
                  :variant="activeTab === 'all' ? 'soft' : 'ghost'"
                  :label="`全部 (${ws.formalProjects.value.length})`"
                  class="rounded-full px-2.5"
                  @click="activeTab = 'all'"
                />
                <UButton
                  size="xs"
                  :color="activeTab === 'starred' ? 'primary' : 'neutral'"
                  :variant="activeTab === 'starred' ? 'soft' : 'ghost'"
                  :label="`已星标 (${starredCount})`"
                  icon="i-lucide-star"
                  class="rounded-full px-2.5"
                  @click="activeTab = 'starred'"
                />
                <UButton
                  size="xs"
                  :color="activeTab === 'root' ? 'primary' : 'neutral'"
                  :variant="activeTab === 'root' ? 'soft' : 'ghost'"
                  label="顶层项目"
                  class="rounded-full px-2.5"
                  @click="activeTab = 'root'"
                />
              </div>

              <UInput
                v-model="searchText"
                size="sm"
                icon="i-lucide-search"
                placeholder="搜索名称、Key 或描述..."
                class="w-full sm:w-72"
              >
                <template v-if="searchText" #trailing>
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="link"
                    icon="i-lucide-x"
                    aria-label="清空搜索"
                    @click="searchText = ''"
                  />
                </template>
              </UInput>
            </div>
          </div>

          <div class="min-h-0 flex-1 overflow-y-auto px-3 py-3 sm:px-6 sm:py-4">
            <div v-if="filteredProjects.length === 0" class="mx-auto mt-10 max-w-sm rounded-lg border border-dashed border-default p-6 text-center space-y-2">
              <p class="text-sm font-medium text-default">
                {{ activeTab === 'starred' ? '尚未星标任何项目' : '未找到匹配的项目' }}
              </p>
              <p class="text-xs text-muted">
                {{ activeTab === 'starred' ? '点击项目左侧星标即可固定到侧栏快捷访问。' : '尝试调整搜索词或筛选标签。' }}
              </p>
            </div>

            <div v-else class="overflow-hidden rounded-lg border border-default bg-default divide-y divide-default">
              <div
                v-for="proj in filteredProjects"
                :key="proj.id"
                class="flex items-center gap-2.5 px-3 py-2.5 transition-colors hover:bg-elevated/45"
                :style="!hasSearch && activeTab === 'all' && proj.depth > 0 ? { paddingLeft: `${12 + proj.depth * 20}px` } : undefined"
              >
                <button
                  type="button"
                  class="flex size-7 shrink-0 items-center justify-center rounded-md transition-colors hover:bg-elevated"
                  :class="proj.isStarred ? 'text-warning' : 'text-muted hover:text-warning'"
                  :aria-label="proj.isStarred ? `取消星标 ${proj.name}` : `星标 ${proj.name}`"
                  :title="proj.isStarred ? '取消星标（从侧栏移除）' : '星标固定到侧栏'"
                  @click.stop="ws.toggleProjectStar(proj.id)"
                >
                  <UIcon
                    name="i-lucide-star"
                    class="size-4"
                    :class="proj.isStarred ? 'fill-current' : ''"
                  />
                </button>

                <button
                  type="button"
                  class="flex min-w-0 flex-1 items-center gap-2.5 text-left"
                  @click="enterProject(proj)"
                >
                  <UIcon
                    :name="!hasSearch && activeTab === 'all' && proj.depth > 0 ? 'i-lucide-corner-down-right' : 'i-lucide-box'"
                    class="size-4 shrink-0 text-muted"
                  />
                  <span v-if="proj.keyPrefix" class="shrink-0 rounded bg-elevated px-1.5 py-0.5 font-mono text-xs text-muted">
                    {{ proj.keyPrefix }}
                  </span>
                  <span class="min-w-0 flex-1">
                    <span class="block truncate text-sm font-medium text-default">{{ proj.name }}</span>
                    <span v-if="proj.description" class="block truncate text-xs text-muted">{{ proj.description }}</span>
                  </span>
                </button>

                <UBadge
                  :color="PROJECT_VISIBILITY_META[proj.visibility].color"
                  variant="subtle"
                  size="xs"
                  class="hidden sm:inline-flex shrink-0"
                >
                  {{ proj.visibility }}
                </UBadge>

                <span class="w-12 shrink-0 text-right font-mono text-xs text-muted tabular-nums">
                  {{ proj.taskCount }} 项
                </span>

                <UButton
                  v-if="!isGuestWorkspace || proj.ownerPrincipalId === ws.meta.value.me?.principalId"
                  :to="getProjectSettingsPath(proj.id, routeWsId ?? ws.activeWorkspaceId.value)"
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-sliders-horizontal"
                  aria-label="项目设置"
                />
              </div>
            </div>
          </div>
        </div>
      </template>
    </UDashboardPanel>

    <UModal v-model:open="createTaskOpen" title="新建任务" :ui="{ content: 'sm:max-w-3xl' }">
      <template #body>
        <div class="h-[min(70dvh,640px)]">
          <TaskComposer
            :projects="ws.meta.value.projects"
            :cycles="ws.meta.value.cycles"
            :submitting="createTaskSubmitting"
            @create="handleCreateTask"
            @cancel="createTaskOpen = false"
          />
        </div>
      </template>
    </UModal>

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
