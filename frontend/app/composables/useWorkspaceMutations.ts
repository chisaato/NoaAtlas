import {
  getTaskRouteKey,
  type ProjectVisibility,
  type SavedViewItem,
  type TaskDetail,
  type TaskPriority,
  type WorkspaceItem
} from '~/types/atlas'
import { isOfflineNow } from '~/composables/useOfflineSync'
import { isTransientOfflineError } from '~/utils/offlineOutbox'
import { warmCreatedTaskCache } from '~/utils/taskCreationCache'
import { getWorkspacePath, getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

export interface WorkspaceCreateTaskPayload {
  title: string
  projectId?: string
  priority: TaskPriority
  cycleId?: string
  emoji?: string
  descriptionMd?: string
  labelIds?: string[]
  continuousAdd: boolean
}

export interface UseWorkspaceMutationsOptions {
  /** 创建/切换 Scope 后是否需要跳回首页（详情页使用） */
  navigateHomeOnScopeChange?: boolean
  onTaskCreatedOffline?: (localTask: TaskDetail) => void
  onTaskCreatedOnline?: (created: TaskDetail, ctx: { continuousAdd: boolean; stillOnPage: boolean }) => Promise<void> | void
  onViewCreated?: (created: SavedViewItem) => void
  onWorkspaceSwitched?: () => Promise<void> | void
}

export function formatJqlValidationError(check: { error?: string; line?: number; column?: number }): string {
  const base = check.error || 'JQL 语法有误'
  return typeof check.line === 'number' && typeof check.column === 'number'
    ? `${base}（第 ${check.line} 行，第 ${check.column} 列）`
    : base
}

/**
 * 深模块：收拢工作台与详情页共用的 Task / View / Cycle / Project / Workspace 变更流、离线入队与弹窗状态。
 */
export function useWorkspaceMutations(options: UseWorkspaceMutationsOptions = {}) {
  const router = useRouter()
  const route = useRoute()
  const toast = useToast()
  const api = useAtlasApi()
  const ws = useAtlasWorkspace()
  const cache = useAtlasCache()
  const sync = useOfflineSync()

  function resolveHomePath(): string {
    const wsId = ws.activeWorkspaceId.value ?? ws.activeWorkspace.value?.id
    return wsId ? getWorkspacePath(wsId) : '/'
  }

  function resolveTaskPath(taskKeyOrId: string, workspaceId?: string | null): string {
    const wsId = workspaceId ?? ws.activeWorkspaceId.value ?? ws.activeWorkspace.value?.id
    return wsId ? getWorkspaceTaskPath(wsId, taskKeyOrId) : `/tasks/${encodeURIComponent(taskKeyOrId)}`
  }

  const createTaskOpen = ref(false)
  const createTaskSubmitting = ref(false)
  let modalClosedWhileSubmitting = false
  let isUnmounted = false

  watch(createTaskOpen, (open) => {
    if (!open && createTaskSubmitting.value) {
      modalClosedWhileSubmitting = true
    }
  })

  if (getCurrentInstance()) {
    onBeforeUnmount(() => {
      isUnmounted = true
    })
  }

  const createViewOpen = ref(false)
  const createViewSubmitting = ref(false)
  const createViewError = ref<string | null>(null)

  const cycleModalOpen = ref(false)
  const cycleSubmitting = ref(false)

  const projectModalOpen = ref(false)
  const projectSubmitting = ref(false)

  const workspaceModalOpen = ref(false)

  function openCreateViewModal() {
    createViewError.value = null
    createViewOpen.value = true
  }

  function openCreateProject() {
    projectModalOpen.value = true
  }

  function openCreateWorkspace() {
    workspaceModalOpen.value = true
  }

  async function handleCreateTask(
    payload: WorkspaceCreateTaskPayload,
    done: (ok: boolean) => void
  ) {
    createTaskSubmitting.value = true
    modalClosedWhileSubmitting = false
    const startRoute = route.fullPath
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
      options.onTaskCreatedOffline?.(localTask)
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
      void router.push(resolveTaskPath(localTask.id))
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
      warmCreatedTaskCache(cache, ws.meta, created)
      done(true)
      const targetKey = getTaskRouteKey(created)
      const stillOnPage = !isUnmounted && route.fullPath === startRoute
      const shouldHijack = stillOnPage && !modalClosedWhileSubmitting

      // 非阻塞后台刷新元数据，避免慢请求拖住详情页秒跳
      void ws.refreshMetadata({ force: true }).catch(() => {})
      if (options.onTaskCreatedOnline) {
        void Promise.resolve(options.onTaskCreatedOnline(created, {
          continuousAdd: payload.continuousAdd,
          stillOnPage
        })).catch(() => {})
      }

      if (payload.continuousAdd) {
        toast.add({
          title: `已创建 ${created.displayKey}`,
          description: created.title,
          color: 'success',
          actions: [{
            label: '查看任务',
            onClick: () => { void router.push(resolveTaskPath(targetKey, created.workspaceId)) }
          }]
        })
        return
      }

      if (!shouldHijack) {
        toast.add({
          title: `已创建 ${created.displayKey}`,
          description: created.title,
          color: 'success',
          actions: [{
            label: '查看任务',
            onClick: () => { void router.push(resolveTaskPath(targetKey, created.workspaceId)) }
          }]
        })
        return
      }

      createTaskOpen.value = false
      toast.add({
        title: `已创建 ${created.displayKey}`,
        description: created.title,
        color: 'success'
      })
      await router.push(resolveTaskPath(targetKey, created.workspaceId))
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

  async function handleCreateView(payload: { name: string; jql: string }) {
    createViewSubmitting.value = true
    createViewError.value = null
    try {
      if (payload.jql) {
        const check = await api.validateJql(payload.jql)
        if (!check.valid) {
          createViewError.value = formatJqlValidationError(check)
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
      if (options.onViewCreated) {
        options.onViewCreated(created)
      } else {
        ws.activateView(created)
      }
      if (options.navigateHomeOnScopeChange) {
        void router.push(resolveHomePath())
      } else {
        toast.add({ title: `已保存视图「${created.name}」`, color: 'success' })
      }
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
      if (!options.navigateHomeOnScopeChange) {
        toast.add({ title: `已创建 Cycle：${created.name}`, color: 'success' })
      }
      await ws.refreshMetadata()
      ws.selectScope('cycle', created.id, { resetDisplayToList: true })
      if (options.navigateHomeOnScopeChange) {
        void router.push(resolveHomePath())
      }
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
      if (!options.navigateHomeOnScopeChange) {
        toast.add({ title: `已创建项目 ${created.name}`, color: 'success' })
      }
      await ws.refreshMetadata()
      ws.selectScope('project', created.id, { resetDisplayToList: true })
      if (options.navigateHomeOnScopeChange) {
        void router.push(resolveHomePath())
      }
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

  async function handleSwitchWorkspace(workspaceId: string) {
    try {
      const navigated = await ws.switchWorkspace(workspaceId)
      if (!navigated && options.onWorkspaceSwitched) {
        await options.onWorkspaceSwitched()
      }
      if (!navigated && options.navigateHomeOnScopeChange) {
        await router.push(getWorkspacePath(workspaceId))
      }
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

  return {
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
  }
}
