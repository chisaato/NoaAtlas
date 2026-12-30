import type { ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import { syncAtlasCacheOwner } from '~/composables/useAtlasCache'
import {
  readPersistedViewState,
  readPersistedViewStateFromOfflineDb,
  writePersistedViewState
} from '~/utils/pagePersistence'
import { readStorageString, writeStorageJson, writeStorageString } from '~/utils/storage'
import {
  DEFAULT_TASK_SORT,
  parseTaskSortPreference,
  type TaskSortDir,
  type TaskSortField,
  type TaskSortPreference
} from '~/utils/taskSorting'
import type {
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  ProjectItem,
  SavedViewItem,
  TaskLabelItem,
  TaskLinkTypeItem,
  WorkflowItem,
  WorkspaceItem
} from '~/types/atlas'

export type ScopeKind = 'project' | 'cycle'
export type DisplayMode = 'list' | 'board' | 'starmap'
export type QuickFilter = 'all' | 'active' | 'open'

const WORKSPACE_STORAGE_KEY = 'noa_atlas_workspace_id'
const TASK_SORT_STORAGE_KEY = 'noa_atlas_task_sort'

function readStoredTaskSort(): TaskSortPreference {
  return parseTaskSortPreference(readStorageString(TASK_SORT_STORAGE_KEY))
}

function writeStoredTaskSort(pref: TaskSortPreference) {
  writeStorageJson(TASK_SORT_STORAGE_KEY, pref)
}

function readStoredWorkspaceId(): string | null {
  return readStorageString(WORKSPACE_STORAGE_KEY)
}

function writeStoredWorkspaceId(workspaceId: string | null) {
  writeStorageString(WORKSPACE_STORAGE_KEY, workspaceId)
}

export interface WorkspaceMetadata {
  me: PrincipalContext | null
  workspaces: WorkspaceItem[]
  principals: PrincipalItem[]
  workflows: WorkflowItem[]
  projects: ProjectItem[]
  cycles: CycleItem[]
  savedViews: SavedViewItem[]
  linkTypes: TaskLinkTypeItem[]
  loaded: boolean
}

export function useAtlasWorkspace() {
  const api = useAtlasApi()
  const cache = useAtlasCache()

  // 与 useAtlasApi 共享当前工作区 ID，确保 X-Workspace-Id 自动注入保持一致
  const activeWorkspaceId = api.activeWorkspaceId
  if (!activeWorkspaceId.value) {
    activeWorkspaceId.value = readStoredWorkspaceId()
  }

  // 共享元数据（在 `/` 工作台与 `/tasks/[id]` 详情页之间复用，避免切页反复空闪烁）
  const meta = useState<WorkspaceMetadata>('atlas-meta', () => ({
    me: null,
    workspaces: [],
    principals: [],
    workflows: [],
    projects: [],
    cycles: [],
    savedViews: [],
    linkTypes: [],
    loaded: false
  }))
  const usingCachedMeta = useState<boolean>('atlas-meta-using-cache', () => false)

  // 第一层：范围（Scope）——项目隔离或用户手动组建的 Cycle，绝不做无范围全表大局观
  const scopeKind = useState<ScopeKind>('atlas-scope-kind', () => 'project')
  const scopeId = useState<string | undefined>('atlas-scope-id', () => undefined)

  // 第二层：过滤（View / JQL / Ready）——独立于范围，可叠加在任何 Project 或 Cycle 上
  const quickFilter = useState<QuickFilter>('atlas-quick-filter', () => 'all')
  const readyOnly = useState<boolean>('atlas-ready-only', () => false)
  const activeViewId = useState<string | undefined>('atlas-active-view-id', () => undefined)
  const appliedJql = useState<string>('atlas-applied-jql', () => '')
  const selectedLabelIds = useState<string[]>('atlas-selected-label-ids', () => [])
  const availableLabels = useState<TaskLabelItem[]>('atlas-workspace-labels', () => [])
  const labelsLoading = useState<boolean>('atlas-workspace-labels-loading', () => false)

  // 第三层：展示（Display）——按当前视图模式就近呈现
  const displayMode = useState<DisplayMode>('atlas-display-mode', () => 'list')
  const groupBy = useState<SwimlaneAxis>('atlas-group-by', () => 'none')
  const columnAxis = useState<ColumnAxis>('atlas-column-axis', () => 'category')
  const compactDensity = useState<boolean>('atlas-compact-density', () => false)
  const sortField = useState<TaskSortField>('atlas-sort-field', () => DEFAULT_TASK_SORT.field)
  const sortDir = useState<TaskSortDir>('atlas-sort-dir', () => DEFAULT_TASK_SORT.dir)
  const sortHydrated = useState<boolean>('atlas-sort-hydrated', () => false)
  const viewStateHydratedKey = useState<string>('atlas-view-state-hydrated-key', () => '')

  function applyPersistedViewState(saved: NonNullable<ReturnType<typeof readPersistedViewState>>) {
    scopeKind.value = saved.scopeKind
    scopeId.value = saved.scopeId
    displayMode.value = saved.displayMode
    groupBy.value = saved.groupBy
    columnAxis.value = saved.columnAxis
    compactDensity.value = saved.compactDensity
    sortField.value = saved.sortField
    sortDir.value = saved.sortDir
    quickFilter.value = saved.quickFilter
    readyOnly.value = saved.readyOnly
    activeViewId.value = saved.activeViewId
    appliedJql.value = saved.appliedJql
    selectedLabelIds.value = Array.isArray(saved.selectedLabelIds) ? saved.selectedLabelIds : []
  }

  function restorePersistedViewState(workspaceIdOverride?: string | null) {
    const ns = cache.resolveNamespace(workspaceIdOverride)
    if (!ns) return
    const key = `${ns.userId}:${ns.workspaceId}`
    if (viewStateHydratedKey.value === key) return
    viewStateHydratedKey.value = key
    const saved = readPersistedViewState(ns.userId, ns.workspaceId)
    if (!saved) return
    applyPersistedViewState(saved)
  }

  function persistCurrentViewState() {
    const ns = cache.resolveNamespace()
    if (!ns) return
    writePersistedViewState(ns.userId, ns.workspaceId, {
      scopeKind: scopeKind.value,
      scopeId: scopeId.value,
      displayMode: displayMode.value,
      groupBy: groupBy.value,
      columnAxis: columnAxis.value,
      compactDensity: compactDensity.value,
      sortField: sortField.value,
      sortDir: sortDir.value,
      quickFilter: quickFilter.value,
      readyOnly: readyOnly.value,
      activeViewId: activeViewId.value,
      appliedJql: appliedJql.value,
      selectedLabelIds: selectedLabelIds.value
    })
  }

  const viewWatcherAttached = useState<boolean>('atlas-view-state-watcher', () => false)
  if (typeof window !== 'undefined' && !viewWatcherAttached.value) {
    viewWatcherAttached.value = true
    // 使用独立 detached effectScope，避免首个调用页面卸载后持久化 watch 被销毁
    const scope = effectScope(true)
    scope.run(() => {
      watch(
        [
          scopeKind,
          scopeId,
          displayMode,
          groupBy,
          columnAxis,
          compactDensity,
          sortField,
          sortDir,
          quickFilter,
          readyOnly,
          activeViewId,
          appliedJql,
          selectedLabelIds
        ],
        () => {
          if (!meta.value.loaded) return
          persistCurrentViewState()
        }
      )
    })
  }

  if (typeof window !== 'undefined' && !sortHydrated.value) {
    const saved = readStoredTaskSort()
    sortField.value = saved.field
    sortDir.value = saved.dir
    sortHydrated.value = true
  }

  function setTaskSort(field: TaskSortField, dir?: TaskSortDir) {
    sortField.value = field
    if (dir) sortDir.value = dir
    writeStoredTaskSort({ field: sortField.value, dir: sortDir.value })
  }

  function toggleTaskSortDir() {
    sortDir.value = sortDir.value === 'desc' ? 'asc' : 'desc'
    writeStoredTaskSort({ field: sortField.value, dir: sortDir.value })
  }

  const activeWorkspace = computed<WorkspaceItem | null>(() =>
    meta.value.workspaces.find(w => w.id === activeWorkspaceId.value)
    ?? meta.value.workspaces.find(w => w.isDefault)
    ?? meta.value.workspaces[0]
    ?? null
  )

  const formalProjects = computed(() => {
    const list = meta.value.projects.filter(p => !p.isImplicit)
    return list.map(p => ({
      ...p,
      depth: Math.max(0, p.path.split('/').filter(Boolean).length - 1)
    }))
  })

  const implicitProjects = computed(() =>
    meta.value.projects.filter(p => p.isImplicit)
  )

  const activeProject = computed(() =>
    scopeKind.value === 'project'
      ? meta.value.projects.find(p => p.id === scopeId.value)
      : undefined
  )

  const activeCycle = computed(() =>
    scopeKind.value === 'cycle'
      ? meta.value.cycles.find(c => c.id === scopeId.value)
      : undefined
  )

  const activeView = computed(() =>
    meta.value.savedViews.find(v => v.id === activeViewId.value)
  )

  // 确保总有一个合法的显式范围（优先保持当前选中；失效则回退到首个项目，再回退到首个 Cycle）
  function ensureValidScope() {
    if (scopeKind.value === 'project' && scopeId.value) {
      if (meta.value.projects.some(p => p.id === scopeId.value)) return
    }
    if (scopeKind.value === 'cycle' && scopeId.value) {
      if (meta.value.cycles.some(c => c.id === scopeId.value)) return
    }

    const firstFormal = meta.value.projects.find(p => !p.isImplicit)
    const firstAnyProject = firstFormal ?? meta.value.projects[0]
    if (firstAnyProject) {
      scopeKind.value = 'project'
      scopeId.value = firstAnyProject.id
      return
    }

    const firstCycle = meta.value.cycles[0]
    if (firstCycle) {
      scopeKind.value = 'cycle'
      scopeId.value = firstCycle.id
      return
    }

    scopeId.value = undefined
  }

  async function hydrateCachedMetadata(workspaceIdOverride?: string | null): Promise<boolean> {
    const targetWsId = workspaceIdOverride ?? activeWorkspaceId.value ?? readStoredWorkspaceId()
    const cached = await cache.readCachedMeta(targetWsId)
    if (!cached || !cached.loaded) return false
    if (!meta.value.loaded || workspaceIdOverride) {
      meta.value = cached
      usingCachedMeta.value = true
      restorePersistedViewState(targetWsId)
      const ns = cache.resolveNamespace(targetWsId)
      if (ns && !readPersistedViewState(ns.userId, ns.workspaceId)) {
        const dbSaved = await readPersistedViewStateFromOfflineDb(ns.userId, ns.workspaceId)
        if (dbSaved) {
          viewStateHydratedKey.value = `${ns.userId}:${ns.workspaceId}`
          applyPersistedViewState(dbSaved)
        }
      }
      ensureValidScope()
    }
    return true
  }

  async function refreshMetadata(opts?: { force?: boolean }) {
    const metaKey = `meta:${activeWorkspaceId.value ?? 'default'}`
    if (!opts?.force && meta.value.loaded && !cache.shouldRevalidate(metaKey)) {
      return
    }
    // 先尝试从内存/IndexedDB 水合，保证离线冷启动也能秒开工作台
    if (!meta.value.loaded) {
      await hydrateCachedMetadata()
    }
    try {
      // 先拉取当前身份与已加入工作区，校正 activeWorkspaceId 后再以正确的 X-Workspace-Id 拉取业务元数据
      const [meRes, workspaceList] = await Promise.all([
        api.getMe(),
        api.listWorkspaces()
      ])
      await syncAtlasCacheOwner(meRes.principalId)

      const candidateId = activeWorkspaceId.value || readStoredWorkspaceId()
      const resolvedWorkspace = (candidateId ? workspaceList.find(w => w.id === candidateId) : undefined)
        ?? workspaceList.find(w => w.isDefault)
        ?? workspaceList[0]
        ?? null

      activeWorkspaceId.value = resolvedWorkspace?.id ?? null
      writeStoredWorkspaceId(activeWorkspaceId.value)

      const [principalList, workflowList, projectList, cycleList, viewList, linkTypeList] = await Promise.all([
        api.listPrincipals(),
        api.listWorkflows(),
        api.listProjects(),
        api.listCycles(),
        api.listViews(),
        api.listLinkTypes()
      ])
      const nextMeta: WorkspaceMetadata = {
        me: meRes,
        workspaces: workspaceList,
        principals: principalList,
        workflows: workflowList,
        projects: projectList,
        cycles: cycleList,
        savedViews: viewList,
        linkTypes: linkTypeList,
        loaded: true
      }
      meta.value = nextMeta
      usingCachedMeta.value = false
      restorePersistedViewState(activeWorkspaceId.value)
      ensureValidScope()
      persistCurrentViewState()
      if (activeViewId.value && !viewList.some(v => v.id === activeViewId.value)) {
        activeViewId.value = undefined
        appliedJql.value = ''
      }
      cache.markRevalidated(`meta:${activeWorkspaceId.value ?? 'default'}`)
      await cache.writeCachedMeta(nextMeta, activeWorkspaceId.value)
    } catch (err) {
      // 网络暂态失败时保留已水合的本地缓存，不把用户踢回白屏
      if (err instanceof Error && err.name === 'AuthTransientError' && meta.value.loaded) {
        usingCachedMeta.value = true
        return
      }
      throw err
    }
  }

  async function refreshAvailableLabels() {
    if (!api.activeWorkspaceId.value) {
      availableLabels.value = []
      return
    }
    labelsLoading.value = true
    try {
      const targetProjectId = scopeKind.value === 'project' ? scopeId.value : undefined
      const list = await api.listLabels(targetProjectId || undefined)
      availableLabels.value = list
      if (selectedLabelIds.value.length > 0) {
        const validSet = new Set(list.map(l => l.id))
        const filtered = selectedLabelIds.value.filter(id => validSet.has(id))
        if (filtered.length !== selectedLabelIds.value.length) {
          selectedLabelIds.value = filtered
        }
      }
    } catch {
      // 网络暂态失败时保留既有标签缓存
    } finally {
      labelsLoading.value = false
    }
  }

  async function toggleProjectStar(projectId: string) {
    const toast = useToast()
    if (typeof navigator !== 'undefined' && !navigator.onLine) {
      toast.add({ title: '需联网操作', description: '离线状态下暂不支持修改项目星标', color: 'warning' })
      return
    }
    const target = meta.value.projects.find(p => p.id === projectId)
    if (!target) return
    const prevStarred = Boolean(target.isStarred)
    const nextStarred = !prevStarred

    const applyStarLocal = (starred: boolean) => {
      meta.value = {
        ...meta.value,
        projects: meta.value.projects.map(p =>
          p.id === projectId ? { ...p, isStarred: starred } : p
        )
      }
      void cache.writeCachedMeta(meta.value, activeWorkspaceId.value)
    }

    applyStarLocal(nextStarred)
    try {
      if (nextStarred) {
        await api.starProject(projectId)
      } else {
        await api.unstarProject(projectId)
      }
    } catch (err) {
      applyStarLocal(prevStarred)
      toast.add({
        title: nextStarred ? '星标项目失败' : '取消星标失败',
        description: err instanceof Error ? err.message : '请稍后重试',
        color: 'error'
      })
    }
  }

  async function switchWorkspace(workspaceId: string) {
    if (!workspaceId) return
    activeWorkspaceId.value = workspaceId
    writeStoredWorkspaceId(workspaceId)
    scopeId.value = undefined
    activeViewId.value = undefined
    appliedJql.value = ''
    selectedLabelIds.value = []
    availableLabels.value = []
    quickFilter.value = 'all'
    readyOnly.value = false
    const hydrated = await hydrateCachedMetadata(workspaceId)
    if (!hydrated) {
      meta.value = { ...meta.value, loaded: false }
    }
    viewStateHydratedKey.value = ''
    restorePersistedViewState(workspaceId)
    await refreshMetadata({ force: true })
  }

  function selectScope(kind: ScopeKind, id: string, opts?: { resetDisplayToList?: boolean }) {
    scopeKind.value = kind
    scopeId.value = id
    if (opts?.resetDisplayToList) {
      displayMode.value = 'list'
    }
  }

  function activateView(view: SavedViewItem) {
    activeViewId.value = view.id
    appliedJql.value = view.jql
    quickFilter.value = 'all'
    readyOnly.value = false
  }

  function clearJqlOrViewFilter() {
    activeViewId.value = undefined
    appliedJql.value = ''
  }

  function toggleViewFilter(view: SavedViewItem) {
    if (activeViewId.value === view.id) {
      clearJqlOrViewFilter()
      return
    }
    activateView(view)
  }

  function setQuickFilter(filter: QuickFilter) {
    quickFilter.value = filter
    activeViewId.value = undefined
    appliedJql.value = ''
  }

  function clearFilter() {
    activeViewId.value = undefined
    appliedJql.value = ''
    selectedLabelIds.value = []
    quickFilter.value = 'all'
    readyOnly.value = false
  }

  return {
    meta,
    usingCachedMeta,
    activeWorkspaceId,
    activeWorkspace,
    scopeKind,
    scopeId,
    quickFilter,
    readyOnly,
    activeViewId,
    appliedJql,
    selectedLabelIds,
    availableLabels,
    labelsLoading,
    displayMode,
    groupBy,
    columnAxis,
    compactDensity,
    sortField,
    sortDir,
    formalProjects,
    implicitProjects,
    activeProject,
    activeCycle,
    activeView,
    ensureValidScope,
    hydrateCachedMetadata,
    refreshMetadata,
    refreshAvailableLabels,
    toggleProjectStar,
    switchWorkspace,
    selectScope,
    activateView,
    toggleViewFilter,
    clearJqlOrViewFilter,
    setQuickFilter,
    setTaskSort,
    toggleTaskSortDir,
    clearFilter
  }
}
