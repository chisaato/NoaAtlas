export type IssueStatus =
  | 'Backlog'
  | 'Todo'
  | 'InProgress'
  | 'InReview'
  | 'Done'
  | 'Canceled'

export type IssuePriority = 'None' | 'Low' | 'Medium' | 'High' | 'Urgent'

export interface ProjectItem {
  id: string
  key: string
  name: string
  description: string | null
  nextIssueNumber: number
  issueCount: number
  createdAt: string
}

export interface IssueItem {
  id: string
  projectId: string
  projectKey: string
  identifier: string
  title: string
  description: string | null
  status: IssueStatus
  priority: IssuePriority
  sortOrder: number
  createdAt: string
  updatedAt: string
}

export interface CreateProjectPayload {
  key: string
  name: string
  description?: string
}

export interface CreateIssuePayload {
  projectKey: string
  title: string
  description?: string
  status: IssueStatus
  priority: IssuePriority
}

export interface UpdateIssuePayload {
  title?: string
  description?: string
  status?: IssueStatus
  priority?: IssuePriority
  sortOrder?: number
}

export interface StatusMeta {
  value: IssueStatus
  label: string
  icon: string
  color: 'neutral' | 'info' | 'warning' | 'primary' | 'success' | 'error'
}

export interface PriorityMeta {
  value: IssuePriority
  label: string
  icon: string
  color: 'neutral' | 'info' | 'warning' | 'error'
}

export const ISSUE_STATUSES: StatusMeta[] = [
  { value: 'Backlog', label: '待规划', icon: 'i-lucide-circle-dashed', color: 'neutral' },
  { value: 'Todo', label: '待处理', icon: 'i-lucide-circle', color: 'info' },
  { value: 'InProgress', label: '进行中', icon: 'i-lucide-loader', color: 'warning' },
  { value: 'InReview', label: '评审中', icon: 'i-lucide-eye', color: 'primary' },
  { value: 'Done', label: '已完成', icon: 'i-lucide-check-circle-2', color: 'success' },
  { value: 'Canceled', label: '已取消', icon: 'i-lucide-x-circle', color: 'error' }
]

export const ISSUE_PRIORITIES: PriorityMeta[] = [
  { value: 'Urgent', label: '紧急', icon: 'i-lucide-alert-octagon', color: 'error' },
  { value: 'High', label: '高', icon: 'i-lucide-signal-high', color: 'warning' },
  { value: 'Medium', label: '中', icon: 'i-lucide-signal-medium', color: 'info' },
  { value: 'Low', label: '低', icon: 'i-lucide-signal-low', color: 'neutral' },
  { value: 'None', label: '无', icon: 'i-lucide-minus', color: 'neutral' }
]

export const STATUS_MAP: Record<IssueStatus, StatusMeta> = Object.fromEntries(
  ISSUE_STATUSES.map(item => [item.value, item])
) as Record<IssueStatus, StatusMeta>

export const PRIORITY_MAP: Record<IssuePriority, PriorityMeta> = Object.fromEntries(
  ISSUE_PRIORITIES.map(item => [item.value, item])
) as Record<IssuePriority, PriorityMeta>
