<script setup lang="ts">
import {
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type ProjectVisibility,
  type SavedViewItem,
  type TaskDetail,
  type TaskItem,
  type TaskLabelItem,
  type TaskLinkDirection,
  type TaskPriority,
  type WorkspaceItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'
import { buildTaskDetailFromEntity, toTaskEntity } from '~/composables/useAtlasCache'
import { isOfflineNow } from '~/composables/useOfflineSync'
import { isTransientAuthError, isUnauthorizedError } from '~/utils/authError'
import { extractContentConflict, isLocalTaskId, isTransientOfflineError } from '~/utils/offlineOutbox'

const route = useRoute()
const router = useRouter()
const toast = useToast()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const cache = useAtlasCache()
const sync = useOfflineSync()

const taskIdParam = computed(() => String(route.params.id ?? ''))

const task = ref<TaskDetail | null>(null)
const linkCandidates = ref<TaskItem[]>([])
const projectLabels = ref<TaskLabelItem[]>([])
const loading = ref(true)
const detailPending = ref(false)
const loadingMoreActivities = ref(false)
const loadMoreActivitiesError = ref<string | null>(null)
const serverResetSeq = ref(0)
const loadError = ref<string | null>(null)
let latestLoadSeq = 0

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
const projectSubmitting = ref(false)
const workspaceModalOpen = ref(false)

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

async function loadLinkCandidates(projectId: string, seq: number) {
  try {
    // 候选连线列表仅拉取当前任务所属项目子树，避免阻塞详情首屏与全表扫描
    const list = await api.listTasks({
      projectId,
      includeSubtree: true,
      limit: 100
    })
    if (seq === latestLoadSeq) {
      linkCandidates.value = list
    }
  } catch {
    // 候选列表失败不影响正文阅读与编辑
  }
}

async function loadProjectLabels(projectId: string, seq: number) {
  try {
    const list = await api.listLabels(projectId)
    if (seq === latestLoadSeq) {
      projectLabels.value = list
    }
  } catch {
    // 标签列表失败不影响详情主内容阅读
  }
}

async function loadTask(opts?: { force?: boolean }) {
  if (!taskIdParam.value) return
  const seq = ++latestLoadSeq
  const paramKey = taskIdParam.value

  // 1) 同步尝试内存热缓存（完整详情优先，其次列表实体预览）
  let hasFullCache = false
  let hasPreview = false
  const syncDetail = cache.getCachedTaskDetailSync(paramKey)
  if (syncDetail) {
    task.value = syncDetail
    hasFullCache = true
  } else {
    const syncEntity = cache.getCachedTaskEntitySync(paramKey)
    if (syncEntity) {
      task.value = buildTaskDetailFromEntity(syncEntity)
      hasPreview = true
    } else {
      const storedDetail = await cache.readCachedTaskDetail(paramKey)
      if (seq !== latestLoadSeq) return
      if (storedDetail) {
        task.value = storedDetail
        hasFullCache = true
      } else {
        const storedEntity = await cache.readCachedTaskEntity(paramKey)
        if (seq !== latestLoadSeq) return
        if (storedEntity) {
          task.value = buildTaskDetailFromEntity(storedEntity)
          hasPreview = true
        }
      }
    }
  }

  loading.value = !hasFullCache && !hasPreview
  detailPending.value = !hasFullCache && hasPreview
  loadingMoreActivities.value = false
  loadMoreActivitiesError.value = null
  loadError.value = null

  const revalidateKey = `detail:${task.value?.id ?? paramKey.toUpperCase()}`
  if (isLocalTaskId(paramKey)) {
    loading.value = false
    detailPending.value = false
    return
  }
  if (!opts?.force && hasFullCache && !cache.shouldRevalidate(revalidateKey)) {
    if (task.value?.projectId) {
      void loadLinkCandidates(task.value.projectId, seq)
      void loadProjectLabels(task.value.projectId, seq)
    }
    return
  }

  try {
    if (!ws.meta.value.loaded) {
      await ws.hydrateCachedMetadata()
      if (!ws.meta.value.loaded) {
        await ws.refreshMetadata()
      } else {
        void ws.refreshMetadata()
      }
    }
    const detail = await api.getTask(paramKey)
    if (seq !== latestLoadSeq) return
    task.value = detail
    detailPending.value = false
    loading.value = false
    cache.markRevalidated(`detail:${detail.id}`)
    void cache.writeCachedTaskDetail(detail)
    void cache.replaceTaskInCachedLists(toTaskEntity(detail))
    await syncCanonicalRoute(detail)
    void loadLinkCandidates(detail.projectId, seq)
    void loadProjectLabels(detail.projectId, seq)
  } catch (err) {
    if (seq !== latestLoadSeq) return
    if (isUnauthorizedError(err)) {
      await router.replace(`/login?redirect=${encodeURIComponent(route.fullPath)}`)
      return
    }
    if (isTransientAuthError(err)) {
      detailPending.value = false
      loadError.value = task.value ? null : (err instanceof Error ? err.message : '网络瞬断')
      return
    }
    if (!task.value) {
      loadError.value = err instanceof Error ? err.message : '读取任务失败'
    }
    detailPending.value = false
  } finally {
    if (seq === latestLoadSeq) {
      loading.value = false
    }
  }
}

function handleDetailRevalidate() {
  if (document.visibilityState === 'hidden') return
  if (!navigator.onLine) return
  void loadTask()
}

onMounted(() => {
  window.addEventListener('online', handleDetailRevalidate)
  document.addEventListener('visibilitychange', handleDetailRevalidate)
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

watch(
  () => sync.lastServerAppliedTask.value,
  (applied) => {
    if (!applied || !task.value) return
    if (applied.task.id !== task.value.id) return
    task.value = applied.task
    serverResetSeq.value += 1
  }
)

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
  const currentTask = task.value
  const modifiesContent = 'title' in payload || 'descriptionMd' in payload
  const requestPayload: Record<string, unknown> = {
    ...payload,
    ...(modifiesContent && currentTask?.updatedAt && !isLocalTaskId(idOrKey)
      ? { expectedUpdatedAt: currentTask.updatedAt }
      : {})
  }

  const enqueueLocal = async () => {
    if (currentTask) {
      task.value = {
        ...currentTask,
        ...(typeof payload.title === 'string' ? { title: payload.title } : {}),
        ...(typeof payload.descriptionMd === 'string' ? { descriptionMd: payload.descriptionMd } : {}),
        ...(typeof payload.priority === 'string' ? { priority: payload.priority as TaskPriority } : {}),
        ...(typeof payload.stateId === 'string' ? { stateId: payload.stateId } : {})
      }
    }
    await sync.enqueueUpdateTask(
      {
        taskId: idOrKey,
        ...requestPayload,
        baseTitle: currentTask?.title,
        baseDescriptionMd: currentTask?.descriptionMd ?? null
      },
      currentTask ? `${currentTask.displayKey} ${currentTask.title}` : idOrKey
    )
    saveState.value = 'saved'
    done?.(true)
    toast.add({ title: '已暂存修改，恢复联网后自动同步', color: 'warning' })
  }

  try {
    if (isOfflineNow() || isLocalTaskId(idOrKey)) {
      await enqueueLocal()
      return
    }
    const updated = await api.updateTask(idOrKey, requestPayload)
    task.value = updated
    void cache.writeCachedTaskDetail(updated)
    void cache.replaceTaskInCachedLists(toTaskEntity(updated))
    saveState.value = 'saved'
    done?.(true)
    saveResetTimer = setTimeout(() => {
      if (saveState.value === 'saved') saveState.value = 'idle'
    }, 2000)
    await syncCanonicalRoute(updated)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    if (isTransientOfflineError(err)) {
      await enqueueLocal()
      return
    }
    const conflict = extractContentConflict(err)
    if (conflict) {
      await sync.enqueueContentConflict(
        {
          taskId: idOrKey,
          ...requestPayload,
          baseTitle: currentTask?.title,
          baseDescriptionMd: currentTask?.descriptionMd ?? null
        },
        currentTask ? `${currentTask.displayKey} ${currentTask.title}` : idOrKey,
        conflict
      )
      saveState.value = 'error'
      done?.(false)
      toast.add({
        title: '检测到正文冲突',
        description: '已在同步队列抽屉中打开对比，请选择覆盖或采用云端版本。',
        color: 'warning'
      })
      return
    }
    saveState.value = 'error'
    done?.(false)
    toast.add({ title: '更新失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleDelete(idOrKey: string) {
  if (isOfflineNow() || isLocalTaskId(idOrKey)) {
    sync.notifyOnlineRequired('删除任务')
    return
  }
  try {
    await api.deleteTask(idOrKey)
    toast.add({ title: '任务已删除', color: 'neutral' })
    await ws.refreshMetadata({ force: true })
    void router.push('/')
  } catch (err) {
    toast.add({ title: '删除失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleLoadMoreActivities() {
  const current = task.value
  if (!current || loadingMoreActivities.value || !current.activitiesHasMore || !current.activitiesNextCursor) {
    return
  }
  if (isOfflineNow() || isLocalTaskId(current.id)) {
    sync.notifyOnlineRequired('加载更早动态')
    return
  }

  const targetTaskId = current.id
  const cursor = current.activitiesNextCursor
  loadingMoreActivities.value = true
  loadMoreActivitiesError.value = null

  try {
    const page = await api.listTaskActivities(targetTaskId, { cursor, limit: 30 })
    if (!task.value || task.value.id !== targetTaskId) return
    const existingIds = new Set(task.value.activities.map(a => a.id))
    const appended = page.items.filter(a => !existingIds.has(a.id))
    const updated: TaskDetail = {
      ...task.value,
      activities: [...task.value.activities, ...appended],
      activitiesHasMore: page.hasMore,
      activitiesNextCursor: page.nextCursor ?? null
    }
    task.value = updated
    void cache.writeCachedTaskDetail(updated)
  } catch (err) {
    if (task.value?.id !== targetTaskId) return
    loadMoreActivitiesError.value = err instanceof Error ? err.message : '加载更早动态失败，请重试'
  } finally {
    if (!task.value || task.value.id === targetTaskId) {
      loadingMoreActivities.value = false
    }
  }
}

async function handleComment(idOrKey: string, contentMd: string, done?: (ok: boolean) => void) {
  const queueComment = async () => {
    const optimisticActivity = await sync.enqueueAddComment(idOrKey, contentMd, task.value?.displayKey ?? idOrKey)
    if (task.value) {
      task.value = {
        ...task.value,
        activities: [optimisticActivity, ...task.value.activities]
      }
    }
    toast.add({ title: '评论已暂存，联网后自动同步', color: 'warning' })
    done?.(true)
  }

  try {
    if (isOfflineNow() || isLocalTaskId(idOrKey)) {
      await queueComment()
      return
    }
    await api.addComment(idOrKey, contentMd)
    const refreshed = await api.getTask(idOrKey)
    task.value = refreshed
    void cache.writeCachedTaskDetail(refreshed)
    done?.(true)
  } catch (err) {
    if (isTransientOfflineError(err)) {
      await queueComment()
      return
    }
    toast.add({ title: '发送失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
    done?.(false)
  }
}

async function handleAddChild(parentId: string, projectId: string, title: string) {
  const queueChild = async () => {
    const optimisticSubtask = await sync.enqueueAddSubtask(parentId, projectId, title)
    if (task.value) {
      task.value = {
        ...task.value,
        childTotal: task.value.childTotal + 1,
        children: [...task.value.children, optimisticSubtask]
      }
    }
    toast.add({ title: '子任务已暂存，联网后自动同步', color: 'warning' })
  }

  try {
    if (isOfflineNow() || isLocalTaskId(parentId)) {
      await queueChild()
      return
    }
    await api.createTask({ projectId, parentTaskId: parentId, title })
    const refreshed = await api.getTask(parentId)
    task.value = refreshed
    void cache.writeCachedTaskDetail(refreshed)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    if (isTransientOfflineError(err)) {
      await queueChild()
      return
    }
    toast.add({ title: '添加子任务失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleAddLink(
  sourceKey: string,
  targetKey: string,
  options: { linkTypeKey: string; direction: TaskLinkDirection },
  done: (ok: boolean) => void
) {
  if (isOfflineNow() || isLocalTaskId(sourceKey) || isLocalTaskId(targetKey)) {
    done(false)
    sync.notifyOnlineRequired('建立任务依赖关联')
    return
  }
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
  if (isOfflineNow() || isLocalTaskId(sourceKey) || isLocalTaskId(targetKey)) {
    sync.notifyOnlineRequired('移除任务依赖关联')
    return
  }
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
    labelIds?: string[]
    continuousAdd: boolean
  },
  done: (ok: boolean) => void
) {
  createTaskSubmitting.value = true
  const enqueueLocalCreate = async () => {
    const project = ws.meta.value.projects.find(p => p.id === payload.projectId)
    const optimistic = await sync.enqueueCreateTask(
      {
        title: payload.title,
        projectId: payload.projectId,
        priority: payload.priority,
        cycleId: payload.cycleId,
        emoji: payload.emoji,
        descriptionMd: payload.descriptionMd,
        labelIds: payload.labelIds
      },
      project
    )
    done(true)
    if (payload.continuousAdd) {
      toast.add({
        title: '已暂存离线任务',
        description: `${optimistic.title}，联网后自动同步`,
        color: 'warning'
      })
      return
    }
    createTaskOpen.value = false
    toast.add({
      title: '已暂存离线任务',
      description: '恢复网络后将自动同步并分配正式编号。',
      color: 'warning'
    })
    void router.push(`/tasks/${encodeURIComponent(optimistic.id)}`)
  }

  try {
    if (isOfflineNow()) {
      await enqueueLocalCreate()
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
    await ws.refreshMetadata({ force: true })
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
    if (isTransientOfflineError(err)) {
      await enqueueLocalCreate()
      return
    }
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
    await ws.refreshMetadata()
    ws.selectScope('project', created.id, { resetDisplayToList: true })
    void router.push('/')
  } catch (err) {
    toast.add({ title: '创建项目失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    projectSubmitting.value = false
  }
}

async function handleSwitchPrincipal(id: string) {
  api.activePrincipalId.value = id
  await ws.refreshMetadata()
  await loadTask()
}

function openCreateWorkspace() {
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
      @open-create-view="createViewOpen = true"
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
