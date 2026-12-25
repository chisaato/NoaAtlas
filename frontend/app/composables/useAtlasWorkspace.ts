import type { ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import type {
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  ProjectItem,
  SavedViewItem,
  TaskLinkTypeItem,
  WorkflowItem,
  WorkspaceItem
} from '~/types/atlas'

export type ScopeKind = 'project' | 'cycle'
export type DisplayMode = 'list' | 'board' | 'starmap'
export type QuickFilter = 'all' | 'ready'

const WORKSPACE_STORAGE_KEY = 'noa_atlas_workspace_id'

function readStoredWorkspaceId(): string | null {
  if (typeof window === 'undefined') return null
  try {
    const val = window.localStorage.getItem(WORKSPACE_STORAGE_KEY)?.trim()
    return val || null
  } catch {
    return null
  }
}

function writeStoredWorkspaceId(workspaceId: string | null) {
  if (typeof window === 'undefined') return
  try {
    if (workspaceId) {
      window.localStorage.setItem(WORKSPACE_STORAGE_KEY, workspaceId)
    } else {
      window.localStorage.removeItem(WORKSPACE_STORAGE_KEY)
    }
  } catch {
    // 忽略受限存储模式异常
  }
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

  // 第一层：范围（Scope）——项目隔离或用户手动组建的 Cycle，绝不做无范围全表大局观
  const scopeKind = useState<ScopeKind>('atlas-scope-kind', () => 'project')
  const scopeId = useState<string | undefined>('atlas-scope-id', () => undefined)

  // 第二层：过滤（View / JQL）——独立于范围，可叠加在任何 Project 或 Cycle 上
  const quickFilter = useState<QuickFilter>('atlas-quick-filter', () => 'all')
  const activeViewId = useState<string | undefined>('atlas-active-view-id', () => undefined)
  const appliedJql = useState<string>('atlas-applied-jql', () => '')

  // 第三层：展示（Display）——顶栏常驻，不绑定在 View 上
  const displayMode = useState<DisplayMode>('atlas-display-mode', () => 'list')
  const groupBy = useState<SwimlaneAxis>('atlas-group-by', () => 'none')
  const columnAxis = useState<ColumnAxis>('atlas-column-axis', () => 'category')
  const compactDensity = useState<boolean>('atlas-compact-density', () => false)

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

  async function refreshMetadata() {
    // 先拉取当前身份与已加入工作区，校正 activeWorkspaceId 后再以正确的 X-Workspace-Id 拉取业务元数据
    const [meRes, workspaceList] = await Promise.all([
      api.getMe(),
      api.listWorkspaces()
    ])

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
    meta.value = {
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
    ensureValidScope()
    if (activeViewId.value && !viewList.some(v => v.id === activeViewId.value)) {
      activeViewId.value = undefined
      appliedJql.value = ''
    }
  }

  async function switchWorkspace(workspaceId: string) {
    if (!workspaceId) return
    activeWorkspaceId.value = workspaceId
    writeStoredWorkspaceId(workspaceId)
    scopeId.value = undefined
    activeViewId.value = undefined
    appliedJql.value = ''
    quickFilter.value = 'all'
    await refreshMetadata()
  }

  function selectScope(kind: ScopeKind, id: string, opts?: { resetDisplayToList?: boolean }) {
    scopeKind.value = kind
    scopeId.value = id
    if (opts?.resetDisplayToList) {
      displayMode.value = 'list'
    }
  }

  function toggleViewFilter(view: SavedViewItem) {
    if (activeViewId.value === view.id) {
      activeViewId.value = undefined
      appliedJql.value = ''
      return
    }
    activeViewId.value = view.id
    appliedJql.value = view.jql
    quickFilter.value = 'all'
  }

  function clearFilter() {
    activeViewId.value = undefined
    appliedJql.value = ''
    quickFilter.value = 'all'
  }

  return {
    meta,
    activeWorkspaceId,
    activeWorkspace,
    scopeKind,
    scopeId,
    quickFilter,
    activeViewId,
    appliedJql,
    displayMode,
    groupBy,
    columnAxis,
    compactDensity,
    formalProjects,
    implicitProjects,
    activeProject,
    activeCycle,
    activeView,
    ensureValidScope,
    refreshMetadata,
    switchWorkspace,
    selectScope,
    toggleViewFilter,
    clearFilter
  }
}
