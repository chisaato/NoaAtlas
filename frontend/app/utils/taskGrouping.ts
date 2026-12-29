import {
  CATEGORY_META,
  PRIORITY_META,
  type TaskItem
} from '../types/atlas'

export type TaskGroupAxis = 'none' | 'wbs' | 'category' | 'project' | 'assignee' | 'priority'

export const TASK_GROUP_BY_ITEMS: Array<{ label: string; value: TaskGroupAxis }> = [
  { label: 'WBS 工作包', value: 'wbs' },
  { label: '不分组', value: 'none' },
  { label: '按阶段分类', value: 'category' },
  { label: '按项目', value: 'project' },
  { label: '按负责人', value: 'assignee' },
  { label: '按优先级', value: 'priority' }
]

export interface TaskGroupBucket {
  key: string
  label: string
  tasks: TaskItem[]
  headerTask?: TaskItem
  headerKey?: string
  progress?: { done: number; total: number }
  isStandalone?: boolean
}

function groupTasksByWbs(tasks: TaskItem[]): TaskGroupBucket[] {
  if (tasks.length === 0) return []

  const byId = new Map<string, TaskItem>()
  for (const task of tasks) {
    byId.set(task.id, task)
  }

  const loadedChildCount = new Map<string, number>()
  for (const task of tasks) {
    if (task.parentTaskId && task.parentTaskId !== task.id && byId.has(task.parentTaskId)) {
      loadedChildCount.set(task.parentTaskId, (loadedChildCount.get(task.parentTaskId) ?? 0) + 1)
    }
  }

  function findLoadedRoot(task: TaskItem): TaskItem {
    let curr = task
    const seen = new Set<string>([curr.id])
    while (curr.parentTaskId && byId.has(curr.parentTaskId) && !seen.has(curr.parentTaskId)) {
      seen.add(curr.parentTaskId)
      curr = byId.get(curr.parentTaskId)!
    }
    return curr
  }

  const wbsBuckets = new Map<string, TaskGroupBucket>()
  const standaloneTasks: TaskItem[] = []

  function ensureLoadedParentBucket(root: TaskItem): TaskGroupBucket {
    const key = `wbs:${root.id}`
    let bucket = wbsBuckets.get(key)
    if (!bucket) {
      bucket = {
        key,
        label: root.title,
        tasks: [],
        headerTask: root,
        headerKey: root.displayKey
      }
      wbsBuckets.set(key, bucket)
    }
    return bucket
  }

  function ensureExternalParentBucket(childWithExternalParent: TaskItem): TaskGroupBucket {
    const parentId = childWithExternalParent.parentTaskId!
    const key = `wbs-ext:${parentId}`
    let bucket = wbsBuckets.get(key)
    if (!bucket) {
      const headerKey = childWithExternalParent.parentDisplayKey ?? childWithExternalParent.parentKey ?? undefined
      const label = childWithExternalParent.parentTitle
        || headerKey
        || '父工作包'
      bucket = {
        key,
        label,
        tasks: [],
        headerKey
      }
      wbsBuckets.set(key, bucket)
    } else {
      if (!bucket.headerKey) {
        bucket.headerKey = childWithExternalParent.parentDisplayKey ?? childWithExternalParent.parentKey ?? undefined
      }
      if (bucket.label === '父工作包' && childWithExternalParent.parentTitle) {
        bucket.label = childWithExternalParent.parentTitle
      }
    }
    return bucket
  }

  for (const task of tasks) {
    const root = findLoadedRoot(task)
    const rootHasExternalParent = Boolean(
      root.parentTaskId && root.parentTaskId !== root.id && !byId.has(root.parentTaskId)
    )

    if (rootHasExternalParent) {
      const bucket = ensureExternalParentBucket(root)
      bucket.tasks.push(task)
      continue
    }

    const rootHasChildren = (loadedChildCount.get(root.id) ?? 0) > 0 || root.childTotal > 0
    if (rootHasChildren) {
      const bucket = ensureLoadedParentBucket(root)
      // 顶层父工作包作为泳道头呈现，不再作为普通卡片重复占格
      if (task.id !== root.id) {
        bucket.tasks.push(task)
      }
      continue
    }

    standaloneTasks.push(task)
  }

  const result: TaskGroupBucket[] = []
  for (const bucket of wbsBuckets.values()) {
    const loadedDone = bucket.tasks.filter(t => t.stateCategory === 'Closed').length
    const loadedTotal = bucket.tasks.length
    if (bucket.headerTask && bucket.headerTask.childTotal >= loadedTotal && bucket.headerTask.childTotal > 0) {
      bucket.progress = {
        done: bucket.headerTask.childDone,
        total: bucket.headerTask.childTotal
      }
    } else {
      bucket.progress = {
        done: loadedDone,
        total: loadedTotal
      }
    }
    result.push(bucket)
  }

  if (standaloneTasks.length > 0) {
    result.push({
      key: 'standalone',
      label: '独立任务',
      tasks: standaloneTasks,
      isStandalone: true
    })
  }

  return result
}

export function groupTasksByAxis(
  tasks: TaskItem[],
  axis: TaskGroupAxis,
  emptyLabel = ''
): TaskGroupBucket[] {
  if (axis === 'none') {
    return [{ key: 'all', label: emptyLabel, tasks }]
  }

  if (axis === 'wbs') {
    return groupTasksByWbs(tasks)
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
