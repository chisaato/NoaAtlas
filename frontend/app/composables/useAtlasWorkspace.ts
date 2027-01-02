import type { ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import { syncAtlasCacheOwner } from '~/composables/useAtlasCache'
import { useStarMapView } from '~/composables/useStarMapView'
import {
  isSameWorkspaceId,
  isScopeValidForWorkspace,
  isWorkspaceMetaSynced
} from '~/utils/workspaceScope'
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
  StarredProjectItem,
  TaskLabelItem,
  TaskLinkTypeItem,
  WorkflowItem,
  WorkspaceItem
} from '~/types/atlas'
import { extractWorkspaceIdFromParam, getWorkspacePath } from '~/utils/workspaceRoutes'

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
  const route = useRoute()
  const router = useRouter()

  // 与 useAtlasApi 共享当前工作区 ID；若当前在 /w/[wsId]/... 路由下，URL 始终为唯一权威
  const activeWorkspaceId = api.activeWorkspaceId
  const routeWsId = extractWorkspaceIdFromParam(route.params.wsId)

  // 共享元数据（在工作台与详情页之间复用，避免切页反复空闪烁）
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
  const metaWorkspaceId = useState<string | null>('atlas-meta-workspace-id', () => null)
  const starredProjects = useState<StarredProjectItem[]>('atlas-starred-projects', () => [])
  const workspaceAccessDenied = useState<string | null>('atlas-ws-access-denied', () => null)
  const usingCachedMeta = useState<boolean>('atlas-meta-using-cache', () => false)
  const refreshSeqState = useState<number>('atlas-meta-refresh-seq', () => 0)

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

  const isMetaSyncedForActiveWorkspace = computed(() =>
    isWorkspaceMetaSynced({
      loaded: meta.value.loaded,
      metaWorkspaceId: metaWorkspaceId.value,
      activeWorkspaceId: activeWorkspaceId.value
    })
  )

  function clearScopedWorkspaceState(nextWorkspaceId: string | null) {
    // 先置 loaded = false 与清空 metaWorkspaceId，确保后续重置不会触发持久化 watch 或跨工作区请求
    meta.value = {
      ...meta.value,
      principals: [],
      workflows: [],
      projects: [],
      cycles: [],
      savedViews: [],
      loaded: false
    }
    metaWorkspaceId.value = null
    usingCachedMeta.value = false
    scopeId.value = undefined
    activeViewId.value = undefined
    appliedJql.value = ''
    selectedLabelIds.value = []
    availableLabels.value = []
    quickFilter.value = 'all'
    readyOnly.value = false
    viewStateHydratedKey.value = ''
    useStarMapView().backToOverview()
    if (nextWorkspaceId !== null || activeWorkspaceId.value !== null) {
      activeWorkspaceId.value = nextWorkspaceId
      writeStoredWorkspaceId(nextWorkspaceId)
    }
  }

  if (routeWsId) {
    const activeMismatch = Boolean(activeWorkspaceId.value) && !isSameWorkspaceId(activeWorkspaceId.value, routeWsId)
    const metaMismatch = Boolean(metaWorkspaceId.value) && !isSameWorkspaceId(metaWorkspaceId.value, routeWsId)
    const hasStaleScoped = meta.value.loaded
      || Boolean(metaWorkspaceId.value)
      || meta.value.projects.length > 0
      || meta.value.cycles.length > 0
      || Boolean(scopeId.value)
    if ((activeMismatch || metaMismatch) && hasStaleScoped) {
      clearScopedWorkspaceState(routeWsId)
    } else {
      activeWorkspaceId.value = routeWsId
    }
  } else if (!activeWorkspaceId.value) {
    activeWorkspaceId.value = readStoredWorkspaceId()
  }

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
    if (!isMetaSyncedForActiveWorkspace.value) return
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
          if (!isMetaSyncedForActiveWorkspace.value) return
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
    if (targetWsId && cached.projects.some(p => !isSameWorkspaceId(p.workspaceId, targetWsId))) {
      return false
    }
    if (targetWsId && activeWorkspaceId.value && !isSameWorkspaceId(activeWorkspaceId.value, targetWsId)) {
      return false
    }
    if (!meta.value.loaded || workspaceIdOverride) {
      meta.value = cached
      metaWorkspaceId.value = targetWsId ?? null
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

  function resolvePreferredWorkspace(workspaceList: WorkspaceItem[]): WorkspaceItem | null {
    const candidateId = activeWorkspaceId.value || readStoredWorkspaceId()
    return (candidateId ? workspaceList.find(w => w.id === candidateId) : undefined)
      ?? workspaceList.find(w => w.isDefault)
      ?? workspaceList[0]
      ?? null
  }

  async function resetScopedViewState(workspaceId: string, opts?: { scopeKind?: ScopeKind; scopeId?: string }) {
    clearScopedWorkspaceState(workspaceId)
    if (opts?.scopeKind) {
      scopeKind.value = opts.scopeKind
    }
    const hydrated = await hydrateCachedMetadata(workspaceId)
    if (!hydrated || !isSameWorkspaceId(activeWorkspaceId.value, workspaceId)) {
      return
    }
    if (opts?.scopeKind && opts?.scopeId) {
      const valid = isScopeValidForWorkspace({
        scopeKind: opts.scopeKind,
        scopeId: opts.scopeId,
        workspaceId,
        projects: meta.value.projects,
        cycles: meta.value.cycles
      })
      if (valid) {
        scopeKind.value = opts.scopeKind
        scopeId.value = opts.scopeId
        return
      }
    }
    ensureValidScope()
  }

  async function refreshMetadata(opts?: { force?: boolean; expectedWorkspaceId?: string | null }) {
    const routeTargetWsId = extractWorkspaceIdFromParam(route.params.wsId)
    const explicitWsId = opts?.expectedWorkspaceId ?? routeTargetWsId
    const effectiveKeyWsId = explicitWsId ?? activeWorkspaceId.value ?? 'default'
    const metaKey = `meta:${effectiveKeyWsId}`
    if (
      !opts?.force
      && meta.value.loaded
      && isSameWorkspaceId(metaWorkspaceId.value, effectiveKeyWsId)
      && isSameWorkspaceId(activeWorkspaceId.value, effectiveKeyWsId)
      && !cache.shouldRevalidate(metaKey)
    ) {
      return
    }
    const seq = ++refreshSeqState.value
    // 先尝试从内存/IndexedDB 水合，保证离线冷启动也能秒开工作台
    if (!meta.value.loaded) {
      await hydrateCachedMetadata(explicitWsId)
    }
    try {
      // 先拉取当前身份与已加入工作区，校正 activeWorkspaceId 后再以正确的 X-Workspace-Id 拉取业务元数据
      const [meRes, workspaceList] = await Promise.all([
        api.getMe(),
        api.listWorkspaces()
      ])
      if (seq !== refreshSeqState.value) return
      await syncAtlasCacheOwner(meRes.principalId)
      if (seq !== refreshSeqState.value) return

      if (explicitWsId) {
        const matched = workspaceList.find(w => w.id.toLowerCase() === explicitWsId.toLowerCase())
        if (!matched) {
          workspaceAccessDenied.value = explicitWsId
          const fallback = workspaceList.find(w => w.isDefault) ?? workspaceList[0] ?? null
          meta.value = {
            ...meta.value,
            me: meRes,
            workspaces: workspaceList,
            principals: [],
            workflows: [],
            projects: [],
            cycles: [],
            savedViews: [],
            loaded: true
          }
          metaWorkspaceId.value = null
          scopeId.value = undefined
          if (fallback) {
            activeWorkspaceId.value = fallback.id
            writeStoredWorkspaceId(fallback.id)
          }
          return
        }
        workspaceAccessDenied.value = null
        activeWorkspaceId.value = matched.id
        writeStoredWorkspaceId(matched.id)
      } else {
        workspaceAccessDenied.value = null
        const resolvedWorkspace = resolvePreferredWorkspace(workspaceList)
        activeWorkspaceId.value = resolvedWorkspace?.id ?? null
        writeStoredWorkspaceId(activeWorkspaceId.value)
      }

      const [principalList, workflowList, projectList, cycleList, viewList, linkTypeList, starredList] = await Promise.all([
        api.listPrincipals(),
        api.listWorkflows(),
        api.listProjects(),
        api.listCycles(),
        api.listViews(),
        api.listLinkTypes(),
        api.listStarredProjects().catch(() => starredProjects.value)
      ])
      if (seq !== refreshSeqState.value) return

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
      metaWorkspaceId.value = activeWorkspaceId.value
      starredProjects.value = starredList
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
      if (seq !== refreshSeqState.value) return
      // 网络暂态失败时保留已水合的本地缓存，不把用户踢回白屏
      if (err instanceof Error && err.name === 'AuthTransientError' && meta.value.loaded) {
        usingCachedMeta.value = true
        return
      }
      throw err
    }
  }

  async function resolveLandingWorkspaceId(): Promise<string | null> {
    if (meta.value.loaded && meta.value.workspaces.length > 0) {
      const matched = resolvePreferredWorkspace(meta.value.workspaces)
      if (matched) {
        activeWorkspaceId.value = matched.id
        writeStoredWorkspaceId(matched.id)
        return matched.id
      }
    }
    const [meRes, workspaceList] = await Promise.all([
      api.getMe(),
      api.listWorkspaces()
    ])
    await syncAtlasCacheOwner(meRes.principalId)
    const resolved = resolvePreferredWorkspace(workspaceList)
    activeWorkspaceId.value = resolved?.id ?? null
    writeStoredWorkspaceId(activeWorkspaceId.value)
    return resolved?.id ?? null
  }

  async function syncWorkspaceFromRoute(wsId: string) {
    if (!wsId) return
    const changed = !isSameWorkspaceId(metaWorkspaceId.value, wsId)
      || !isSameWorkspaceId(activeWorkspaceId.value, wsId)
    if (changed) {
      await resetScopedViewState(wsId)
      await refreshMetadata({ force: true, expectedWorkspaceId: wsId })
      return
    }
    await refreshMetadata({ expectedWorkspaceId: wsId })
  }

  async function refreshAvailableLabels() {
    if (!isMetaSyncedForActiveWorkspace.value) {
      availableLabels.value = []
      return
    }
    labelsLoading.value = true
    try {
      const hasValidProject = scopeKind.value === 'project'
        && isScopeValidForWorkspace({
          scopeKind: 'project',
          scopeId: scopeId.value,
          workspaceId: activeWorkspaceId.value,
          projects: meta.value.projects,
          cycles: meta.value.cycles
        })
      const targetProjectId = hasValidProject ? scopeId.value : undefined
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
      starredProjects.value = await api.listStarredProjects().catch(() => starredProjects.value)
    } catch (err) {
      applyStarLocal(prevStarred)
      toast.add({
        title: nextStarred ? '星标项目失败' : '取消星标失败',
        description: err instanceof Error ? err.message : '请稍后重试',
        color: 'error'
      })
    }
  }

  async function switchWorkspace(
    workspaceId: string,
    opts?: { targetPath?: string; scopeKind?: ScopeKind; scopeId?: string }
  ): Promise<boolean> {
    if (!workspaceId) return false
    const targetUrl = opts?.targetPath ?? getWorkspacePath(workspaceId)
    const query: Record<string, string> = {}
    if (opts?.scopeKind && opts?.scopeId) {
      query.scope = opts.scopeKind
      query.scopeId = opts.scopeId
    }
    if (route.path !== targetUrl || Object.keys(query).length > 0) {
      if (!isSameWorkspaceId(activeWorkspaceId.value, workspaceId) || !isSameWorkspaceId(metaWorkspaceId.value, workspaceId)) {
        clearScopedWorkspaceState(workspaceId)
      }
      await router.push({ path: targetUrl, query })
      return true
    }
    await resetScopedViewState(workspaceId, opts)
    await refreshMetadata({ force: true, expectedWorkspaceId: workspaceId })
    return false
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
    metaWorkspaceId,
    isMetaSyncedForActiveWorkspace,
    starredProjects,
    workspaceAccessDenied,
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
    resolveLandingWorkspaceId,
    syncWorkspaceFromRoute,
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
