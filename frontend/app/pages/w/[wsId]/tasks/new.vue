<script setup lang="ts">
import {
  getTaskRouteKey,
  type CycleItem,
  type ProjectItem,
  type ProjectVisibility,
  type SavedViewItem,
  type WorkspaceItem
} from '~/types/atlas'
import type { CreateTaskPayload } from '~/composables/useTaskComposer'
import { AtlasApiError } from '~/utils/authClient'
import { isOfflineNow } from '~/composables/useOfflineSync'
import { isTransientOfflineError } from '~/utils/offlineOutbox'
import { warmCreatedTaskCache } from '~/utils/taskCreationCache'
import { formatAttachmentMarkdown } from '~/utils/attachments'
import { prepareImageForUpload } from '~/utils/imageCompression'
import { consumeSharedPayload, mergeSharedIntoDraft } from '~/utils/shareTarget'
import { getWorkspaceNewTaskPath, getWorkspacePath, getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const cache = useAtlasCache()
const sync = useOfflineSync()
const toast = useToast()
const { draft, initDraft, hydrateStoredDraftAsync, consumePreserveFlag } = useTaskComposer()
const { routeWsId, syncRouteWorkspace } = useRouteWorkspaceSync()

function getHomePath(): string {
  const wsId = routeWsId.value ?? ws.activeWorkspaceId.value
  return wsId ? getWorkspacePath(wsId) : '/'
}

function getTaskPath(keyOrId: string, wsIdOverride?: string | null): string {
  const wsId = wsIdOverride ?? routeWsId.value ?? ws.activeWorkspaceId.value
  return wsId ? getWorkspaceTaskPath(wsId, keyOrId) : `/tasks/${encodeURIComponent(keyOrId)}`
}

const composerRef = ref<{ focusTitle: () => void; bumpEditorResetSeq: () => void } | null>(null)
let isUnmounted = false
onBeforeUnmount(() => {
  isUnmounted = true
})
const submitting = ref(false)
const createViewOpen = ref(false)
const createViewSubmitting = ref(false)
const createViewError = ref<string | null>(null)

const cycleModalOpen = ref(false)
const cycleSubmitting = ref(false)

const projectModalOpen = ref(false)
const projectSubmitting = ref(false)

const workspaceModalOpen = ref(false)

onMounted(async () => {
  const keepExisting = consumePreserveFlag()
  const qProjectId = typeof route.query.projectId === 'string' ? route.query.projectId : undefined
  const qCycleId = typeof route.query.cycleId === 'string' ? route.query.cycleId : undefined
  const initProjectId = qProjectId
    ?? (ws.scopeKind.value === 'project' ? ws.scopeId.value : undefined)
  const initCycleId = qCycleId ?? (ws.scopeKind.value === 'cycle' ? ws.scopeId.value : undefined)

  // 先在任何 await 之前同步水合本地草稿，避免子组件 watch(projects) 提前触发空草稿覆盖
  initDraft({
    projectId: initProjectId,
    cycleId: initCycleId,
    keepExisting
  })
  if (draft.value.descriptionMd.trim()) {
    composerRef.value?.bumpEditorResetSeq()
  }

  if (routeWsId.value) {
    await syncRouteWorkspace(routeWsId.value)
  } else if (!ws.meta.value.loaded) {
    await ws.hydrateCachedMetadata()
    try {
      await ws.refreshMetadata()
    } catch (err) {
      if (err instanceof AtlasApiError && err.status === 401) {
        await router.replace(`/login?redirect=${encodeURIComponent(route.fullPath)}`)
        return
      }
      if (!ws.meta.value.loaded) {
        toast.add({
          title: '加载工作区失败',
          description: err instanceof Error ? err.message : '请稍后重试',
          color: 'error'
        })
      }
    }
  }

  if (!draft.value.title.trim() && !draft.value.descriptionMd.trim()) {
    const restored = await hydrateStoredDraftAsync()
    if (restored) {
      composerRef.value?.bumpEditorResetSeq()
    }
  }

  const fallbackProjectId = initProjectId
    ?? ws.meta.value.projects.find(p => !p.isImplicit)?.id
    ?? ws.meta.value.projects[0]?.id

  if (
    ws.meta.value.projects.length > 0
    && (!draft.value.projectId || !ws.meta.value.projects.some(p => p.id === draft.value.projectId))
    && fallbackProjectId
  ) {
    draft.value.projectId = fallbackProjectId
  }
  if ((!draft.value.cycleId || draft.value.cycleId === '__NONE__') && qCycleId) {
    draft.value.cycleId = qCycleId
  }

  if (route.query.shared === '1') {
    const shareId = typeof route.query.shareId === 'string' ? route.query.shareId : undefined
    const cleanedQuery = { ...route.query }
    delete cleanedQuery.shared
    delete cleanedQuery.shareId
    const wsId = routeWsId.value ?? ws.activeWorkspaceId.value
    void router.replace({ path: wsId ? getWorkspaceNewTaskPath(wsId) : '/tasks/new', query: cleanedQuery })

    const shared = await consumeSharedPayload(shareId)
    if (shared) {
      const merged = mergeSharedIntoDraft(draft.value, shared)
      draft.value.title = merged.title
      draft.value.descriptionMd = merged.descriptionMd
      composerRef.value?.bumpEditorResetSeq()

      if (shared.files.length > 0) {
        if (isOfflineNow()) {
          toast.add({
            title: '已导入分享文本',
            description: '当前离线，图片附件需联网后手动添加',
            color: 'warning'
          })
        } else {
          const appended: string[] = []
          for (const rawFile of shared.files) {
            try {
              const file = await prepareImageForUpload(rawFile)
              const uploaded = await api.uploadAttachment(file, {
                projectId: draft.value.projectId || undefined
              })
              const fullUrl = api.authClient.resolveUrl(uploaded.url)
              appended.push(formatAttachmentMarkdown(uploaded.fileName, fullUrl, uploaded.isImage))
            } catch {
              toast.add({ title: `分享附件上传失败：${rawFile.name}`, color: 'error' })
            }
          }
          if (appended.length > 0) {
            draft.value.descriptionMd = draft.value.descriptionMd.trim()
              ? `${draft.value.descriptionMd.trim()}\n\n${appended.join('\n')}`
              : appended.join('\n')
            composerRef.value?.bumpEditorResetSeq()
          }
        }
      }
    }
  }
})

function handleBack() {
  if (window.history.length > 1) {
    router.back()
    return
  }
  void router.push(getHomePath())
}

function handleOpenCreateTask() {
  composerRef.value?.focusTitle()
}

async function handleCreateTask(payload: CreateTaskPayload, done: (ok: boolean) => void) {
  submitting.value = true
  const startRoute = route.fullPath
  const targetProject = ws.meta.value.projects.find(p => p.id === payload.projectId)
  const queueOffline = async () => {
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
    if (payload.continuousAdd) {
      toast.add({ title: '已暂存到同步队列', description: localTask.title, color: 'warning' })
      return
    }
    toast.add({ title: '已离线暂存任务', description: '恢复联网后自动创建并同步', color: 'warning' })
    void router.push(getTaskPath(localTask.id))
  }
  try {
    if (isOfflineNow()) {
      await queueOffline()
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
    warmCreatedTaskCache(cache, ws.meta, created)
    done(true)
    const targetKey = getTaskRouteKey(created)
    const stillOnPage = !isUnmounted && route.fullPath === startRoute
    void ws.refreshMetadata({ force: true }).catch(() => {})

    if (payload.continuousAdd || !stillOnPage) {
      toast.add({
        title: `已创建 ${created.displayKey}`,
        description: created.title,
        color: 'success',
        actions: [{
          label: '查看任务',
          onClick: () => {
            void router.push(getTaskPath(targetKey, created.workspaceId))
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
    await router.push(getTaskPath(targetKey, created.workspaceId))
  } catch (err) {
    if (isTransientOfflineError(err)) {
      await queueOffline()
      return
    }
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
  void router.push(getHomePath())
}

function handleOpenIssues() {
  ws.displayMode.value = 'list'
  void router.push(getHomePath())
}

function handleToggleView(view: SavedViewItem) {
  ws.toggleViewFilter(view)
  void router.push(getHomePath())
}

async function handleCreateCycle(payload: { name: string; goal?: string; isActive: boolean }) {
  cycleSubmitting.value = true
  try {
    const created = await api.createCycle(payload)
    cycleModalOpen.value = false
    await ws.refreshMetadata()
    ws.selectScope('cycle', created.id, { resetDisplayToList: true })
    void router.push(getHomePath())
  } catch (err) {
    toast.add({ title: '创建 Cycle 失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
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
  agentInstructions?: string | null
}) {
  projectSubmitting.value = true
  try {
    const created = await api.createProject(payload)
    projectModalOpen.value = false
    await ws.refreshMetadata()
    ws.selectScope('project', created.id, { resetDisplayToList: true })
    void router.push(getHomePath())
  } catch (err) {
    toast.add({ title: '创建项目失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    projectSubmitting.value = false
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
    void router.push(getHomePath())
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
  workspaceModalOpen.value = true
}

async function handleSwitchWorkspace(workspaceId: string) {
  try {
    await ws.switchWorkspace(workspaceId)
    await router.push(getHomePath())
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
      @select-scope="handleSelectScope"
      @open-issues="handleOpenIssues"
      @toggle-view="handleToggleView"
      @delete-view="handleDeleteView"
      @open-create-task="handleOpenCreateTask"
      @open-create-project="openCreateProject"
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
