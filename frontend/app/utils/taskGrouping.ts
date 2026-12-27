import {
  CATEGORY_META,
  PRIORITY_META,
  type TaskItem
} from '../types/atlas'

export type TaskGroupAxis = 'none' | 'category' | 'project' | 'assignee' | 'priority'

export interface TaskGroupBucket {
  key: string
  label: string
  tasks: TaskItem[]
}

export function groupTasksByAxis(
  tasks: TaskItem[],
  axis: TaskGroupAxis,
  emptyLabel = ''
): TaskGroupBucket[] {
  if (axis === 'none') {
    return [{ key: 'all', label: emptyLabel, tasks }]
  }

  const groups = new Map<string, { label: string; tasks: TaskItem[] }>()
  for (const task of tasks) {
    let key = 'unassigned'
    let label = '未分组'

    if (axis === 'category') {
      key = task.stateCategory
      label = CATEGORY_META[task.stateCategory].label
    } else if (axis === 'project') {
      key = task.projectId
      label = task.projectPrefix ? `${task.projectPrefix} · ${task.projectName}` : task.projectName
    } else if (axis === 'assignee') {
      key = task.assigneePrincipalId ?? 'unassigned'
      label = task.assigneeName ?? '未认领'
    } else if (axis === 'priority') {
      key = task.priority
      label = PRIORITY_META[task.priority].label
    }

    if (!groups.has(key)) {
      groups.set(key, { label, tasks: [] })
    }
    groups.get(key)!.tasks.push(task)
  }

  return Array.from(groups.entries()).map(([key, value]) => ({
    key,
    label: value.label,
    tasks: value.tasks
  }))
}
