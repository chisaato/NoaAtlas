import type { TaskItem } from '../types/atlas'

export interface WbsTreeRow {
  task: TaskItem
  depth: number
  hasLoadedChildren: boolean
  isCollapsed: boolean
  isOrphanChild: boolean
}

export function hasAnyWbsHierarchy(tasks: TaskItem[]): boolean {
  return tasks.some(task => Boolean(task.parentTaskId || task.parentDisplayKey))
}

export function buildWbsTreeRows(
  tasks: TaskItem[],
  collapsedIds: ReadonlySet<string>
): WbsTreeRow[] {
  if (tasks.length === 0) return []

  const byId = new Map<string, TaskItem>()
  for (const task of tasks) {
    byId.set(task.id, task)
  }

  const childrenByParentId = new Map<string, TaskItem[]>()
  const roots: Array<{ task: TaskItem; isOrphanChild: boolean }> = []

  for (const task of tasks) {
    const parentId = task.parentTaskId
    if (parentId && parentId !== task.id && byId.has(parentId)) {
      let siblings = childrenByParentId.get(parentId)
      if (!siblings) {
        siblings = []
        childrenByParentId.set(parentId, siblings)
      }
      siblings.push(task)
    } else {
      roots.push({
        task,
        isOrphanChild: Boolean(parentId && parentId !== task.id && !byId.has(parentId))
      })
    }
  }

  const rows: WbsTreeRow[] = []
  const visited = new Set<string>()

  function markSubtreeVisited(parentId: string) {
    const children = childrenByParentId.get(parentId)
    if (!children) return
    for (const child of children) {
      if (visited.has(child.id)) continue
      visited.add(child.id)
      markSubtreeVisited(child.id)
    }
  }

  function visit(task: TaskItem, depth: number, isOrphanChild: boolean) {
    if (visited.has(task.id)) return
    visited.add(task.id)

    const rawChildren = childrenByParentId.get(task.id) ?? []
    const visibleChildren = rawChildren.filter(child => !visited.has(child.id))
    const hasLoadedChildren = visibleChildren.length > 0
    const isCollapsed = hasLoadedChildren && collapsedIds.has(task.id)

    rows.push({
      task,
      depth,
      hasLoadedChildren,
      isCollapsed,
      isOrphanChild
    })

    if (isCollapsed) {
      markSubtreeVisited(task.id)
      return
    }

    for (const child of visibleChildren) {
      visit(child, depth + 1, false)
    }
  }

  for (const root of roots) {
    visit(root.task, 0, root.isOrphanChild)
  }

  // 防环兜底：若存在全员互为父子的纯环（没有任何 root），按原始顺序补齐展开，避免任务凭空消失
  for (const task of tasks) {
    if (!visited.has(task.id)) {
      visit(task, 0, false)
    }
  }

  return rows
}
