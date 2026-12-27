import { PRIORITY_META, type StateCategory, type TaskItem, type TaskServerSortBy } from '../types/atlas'

export type TaskSortField = 'updatedAt' | 'createdAt' | 'priority' | 'number' | 'state'
export type TaskSortDir = 'desc' | 'asc'

// 后端 Keyset 分页仅支持 updatedAt / createdAt / number，其余字段以 updatedAt 拉取并在客户端辅助排序
export function mapSortFieldToServer(field: TaskSortField): TaskServerSortBy {
  if (field === 'createdAt') return 'createdAt'
  if (field === 'number') return 'number'
  return 'updatedAt'
}

export interface TaskSortPreference {
  field: TaskSortField
  dir: TaskSortDir
}

export const DEFAULT_TASK_SORT: TaskSortPreference = {
  field: 'updatedAt',
  dir: 'desc'
}

export const TASK_SORT_OPTIONS: Array<{ label: string; value: TaskSortField }> = [
  { label: '最近更新', value: 'updatedAt' },
  { label: '最新创建', value: 'createdAt' },
  { label: '优先级', value: 'priority' },
  { label: '编号', value: 'number' },
  { label: '状态阶段', value: 'state' }
]

const STATE_CATEGORY_RANK: Record<StateCategory, number> = {
  Active: 3,
  Open: 2,
  Closed: 1
}

const VALID_SORT_FIELDS = new Set<TaskSortField>(['updatedAt', 'createdAt', 'priority', 'number', 'state'])

export function parseTaskSortPreference(raw: string | null | undefined): TaskSortPreference {
  if (!raw) return { ...DEFAULT_TASK_SORT }
  try {
    const parsed = JSON.parse(raw) as Partial<TaskSortPreference>
    const field = parsed.field && VALID_SORT_FIELDS.has(parsed.field)
      ? parsed.field
      : DEFAULT_TASK_SORT.field
    const dir: TaskSortDir = parsed.dir === 'asc' || parsed.dir === 'desc'
      ? parsed.dir
      : DEFAULT_TASK_SORT.dir
    return { field, dir }
  } catch {
    return { ...DEFAULT_TASK_SORT }
  }
}

function getTimestamp(iso: string | null | undefined): number {
  if (!iso) return 0
  const ts = Date.parse(iso)
  return Number.isFinite(ts) ? ts : 0
}

function comparePrimary(a: TaskItem, b: TaskItem, field: TaskSortField): number {
  if (field === 'updatedAt') {
    return getTimestamp(a.updatedAt) - getTimestamp(b.updatedAt)
  }
  if (field === 'createdAt') {
    return getTimestamp(a.createdAt) - getTimestamp(b.createdAt)
  }
  if (field === 'priority') {
    return PRIORITY_META[a.priority].rank - PRIORITY_META[b.priority].rank
  }
  if (field === 'state') {
    return STATE_CATEGORY_RANK[a.stateCategory] - STATE_CATEGORY_RANK[b.stateCategory]
  }
  return a.number - b.number
}

export function sortTasks(
  tasks: TaskItem[],
  field: TaskSortField,
  dir: TaskSortDir
): TaskItem[] {
  const factor = dir === 'asc' ? 1 : -1
  return [...tasks].sort((a, b) => {
    const primary = comparePrimary(a, b, field)
    if (primary !== 0) {
      return primary * factor
    }
    const updatedTie = getTimestamp(b.updatedAt) - getTimestamp(a.updatedAt)
    if (updatedTie !== 0) {
      return updatedTie
    }
    return b.number - a.number
  })
}
