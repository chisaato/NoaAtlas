export type PrincipalType = 'User' | 'Group'
export type PrincipalKind = 'Human' | 'Agent'
export type ProjectVisibility = 'Private' | 'Shared' | 'Workspace'
export type AclRole = 'Viewer' | 'Member' | 'Admin'
export type StateCategory = 'Open' | 'Active' | 'Closed'
export type TaskResolution = 'None' | 'Completed' | 'Canceled' | 'NotPlanned' | 'Duplicate'
export type TaskPriority = 'None' | 'Low' | 'Medium' | 'High' | 'Urgent'
export type TaskLinkType = 'Blocks' | 'RelatesTo' | 'Duplicates'
// 与后端 Noa.Atlas.Abstractions.Domain.Enums.ViewDisplayType 逐项对齐
export type ViewDisplayType = 'List' | 'Board' | 'Swimlane' | 'Constellation'

export interface PrincipalContext {
  principalId: string
  displayName: string
  kind: PrincipalKind
  isAuthenticatedViaToken: boolean
}

export interface PrincipalItem {
  id: string
  type: PrincipalType
  displayName: string
  kind?: PrincipalKind | null
  username?: string | null
  avatarUrl?: string | null
  createdAt: string
}

export interface WorkflowStateItem {
  id: string
  name: string
  category: StateCategory
  color: string
  sortOrder: number
  isDefault: boolean
}

export interface WorkflowItem {
  id: string
  key: string
  name: string
  description?: string | null
  strictTransitions: boolean
  isSystem: boolean
  states: WorkflowStateItem[]
}

export interface ProjectItem {
  id: string
  parentId?: string | null
  path: string
  name: string
  description?: string | null
  keyPrefix?: string | null
  effectivePrefix?: string | null
  namespaceProjectId: string
  seqCounter: number
  workflowId?: string | null
  effectiveWorkflow: {
    id: string
    key: string
    name: string
    strictTransitions: boolean
    states: WorkflowStateItem[]
  }
  isImplicit: boolean
  visibility: ProjectVisibility
  ownerPrincipalId: string
  taskCount: number
  createdAt: string
}

export interface ProjectAclItem {
  id: string
  principalId: string
  displayName: string
  kind?: PrincipalKind | null
  role: AclRole
  createdAt: string
}

export interface TaskItem {
  id: string
  number: number
  displayKey: string
  projectId: string
  projectName: string
  projectPrefix?: string | null
  isImplicitProject: boolean
  namespaceProjectId: string
  seqNum: number
  shortKey?: string | null
  parentTaskId?: string | null
  stateId: string
  stateName: string
  stateCategory: StateCategory
  stateColor: string
  resolution: TaskResolution
  title: string
  descriptionMd?: string | null
  emoji?: string | null
  priority: TaskPriority
  sortOrder: number
  assigneePrincipalId?: string | null
  assigneeName?: string | null
  assigneeKind?: PrincipalKind | null
  creatorPrincipalId: string
  childTotal: number
  childDone: number
  unresolvedBlockerCount: number
  isReady: boolean
  cycleIds: string[]
  mountedProjectIds: string[]
  createdAt: string
  updatedAt: string
  closedAt?: string | null
}

// 详情接口（GET /api/tasks/{id}，创建/更新同样返回该形态）的展示字段来自可空导航属性，
// 可能缺省或为 null；此处覆盖 TaskItem 上的非空声明，使用方需按可空处理
export interface TaskDetail extends Omit<
  TaskItem,
  | 'projectName'
  | 'projectPrefix'
  | 'isImplicitProject'
  | 'stateName'
  | 'stateCategory'
  | 'stateColor'
  | 'assigneeName'
> {
  projectName?: string | null
  projectPrefix?: string | null
  isImplicitProject?: boolean
  stateName?: string | null
  stateCategory?: StateCategory | null
  stateColor?: string | null
  assigneeName?: string | null
  aliases: string[]
  children: Array<{
    id: string
    number: number
    shortKey?: string | null
    displayKey: string
    title: string
    stateName: string
    stateCategory: StateCategory
    stateColor: string
    priority: TaskPriority
  }>
  links: Array<{
    sourceTaskId: string
    sourceKey: string
    sourceTitle: string
    sourceCategory: StateCategory
    targetTaskId: string
    targetKey: string
    targetTitle: string
    targetCategory: StateCategory
    linkType: TaskLinkType
  }>
  activities: Array<{
    id: string
    actorPrincipalId: string
    actorName: string
    actorKind?: PrincipalKind | null
    action: string
    field?: string | null
    oldValue?: string | null
    newValue?: string | null
    detailMd?: string | null
    isAgentSummary: boolean
    createdAt: string
  }>
}

export interface StarMapNode {
  id: string
  number: number
  displayKey: string
  shortKey?: string | null
  title: string
  emoji?: string | null
  projectId: string
  projectName: string
  projectPrefix?: string | null
  isImplicit: boolean
  parentTaskId?: string | null
  stateName: string
  stateCategory: StateCategory
  stateColor: string
  priority: TaskPriority
  assigneeName?: string | null
  assigneeKind?: PrincipalKind | null
  childTotal: number
  childDone: number
  unresolvedBlockerCount: number
  isReady: boolean
}

export interface StarMapEdge {
  source: string
  target: string
  kind: 'Blocks' | 'RelatesTo' | 'Duplicates' | 'ParentChild'
}

export interface StarMapGraph {
  nodes: StarMapNode[]
  edges: StarMapEdge[]
}

export interface CycleItem {
  id: string
  ownerPrincipalId: string
  name: string
  goal?: string | null
  startsAt?: string | null
  endsAt?: string | null
  isActive: boolean
  createdAt: string
  taskCount: number
  closedCount: number
}

export interface SavedViewItem {
  id: string
  name: string
  jql: string
  displayType: ViewDisplayType
  columnAxis: string
  swimlaneAxis: string
  density: string
  isPinned: boolean
  sortOrder: number
  createdAt: string
}

export const CATEGORY_META: Record<StateCategory, { label: string; color: 'info' | 'warning' | 'success'; icon: string }> = {
  Open: { label: '待处理', color: 'info', icon: 'i-lucide-circle' },
  Active: { label: '进行中', color: 'warning', icon: 'i-lucide-timer' },
  Closed: { label: '已结束', color: 'success', icon: 'i-lucide-check-circle-2' }
}

export const PRIORITY_META: Record<TaskPriority, { label: string; color: 'neutral' | 'info' | 'warning' | 'error'; icon: string; rank: number }> = {
  Urgent: { label: '紧急', color: 'error', icon: 'i-lucide-flame', rank: 4 },
  High: { label: '高', color: 'warning', icon: 'i-lucide-arrow-up', rank: 3 },
  Medium: { label: '中', color: 'info', icon: 'i-lucide-minus', rank: 2 },
  Low: { label: '低', color: 'neutral', icon: 'i-lucide-arrow-down', rank: 1 },
  None: { label: '无', color: 'neutral', icon: 'i-lucide-dot', rank: 0 }
}

export const RESOLUTION_META: Record<TaskResolution, { label: string }> = {
  None: { label: '未完结' },
  Completed: { label: '已完成' },
  Canceled: { label: '已取消' },
  NotPlanned: { label: '暂不计划' },
  Duplicate: { label: '重复任务' }
}
