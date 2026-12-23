import type { ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import type {
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  ProjectItem,
  SavedViewItem,
  WorkflowItem
} from '~/types/atlas'

export type ScopeKind = 'project' | 'cycle'
export type DisplayMode = 'list' | 'board' | 'starmap'
export type QuickFilter = 'all' | 'ready'

export interface WorkspaceMetadata {
  me: PrincipalContext | null
  principals: PrincipalItem[]
  workflows: WorkflowItem[]
  projects: ProjectItem[]
  cycles: CycleItem[]
  savedViews: SavedViewItem[]
  loaded: boolean
}

export function useAtlasWorkspace() {
  const api = useAtlasApi()

  // 共享元数据（在 `/` 工作台与 `/tasks/[id]` 详情页之间复用，避免切页反复空闪烁）
  const meta = useState<WorkspaceMetadata>('atlas-meta', () => ({
    me: null,
    principals: [],
    workflows: [],
    projects: [],
    cycles: [],
    savedViews: [],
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
    const [meRes, principalList, workflowList, projectList, cycleList, viewList] = await Promise.all([
      api.getMe(),
      api.listPrincipals(),
      api.listWorkflows(),
      api.listProjects(),
      api.listCycles(),
      api.listViews()
    ])
    meta.value = {
      me: meRes,
      principals: principalList,
      workflows: workflowList,
      projects: projectList,
      cycles: cycleList,
      savedViews: viewList,
      loaded: true
    }
    ensureValidScope()
    if (activeViewId.value && !viewList.some(v => v.id === activeViewId.value)) {
      activeViewId.value = undefined
      appliedJql.value = ''
    }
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
    selectScope,
    toggleViewFilter,
    clearFilter
  }
}
