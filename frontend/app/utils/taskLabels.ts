import type { TaskLabelItem } from '../types/atlas'

export interface LabelPickerGroup {
  key: string
  title: string
  exclusive: boolean
  labels: TaskLabelItem[]
}

function normalizeKey(raw: string | null | undefined): string {
  return (raw ?? '').trim().toLowerCase()
}

/**
 * 切换标签选中状态：
 * - 若已选中则取消；
 * - 若未选中且属于互斥标签组（groupKey 非空），自动移除同组其他已选标签再加入新标签；
 * - 否则直接追加。
 */
export function toggleLabelSelection(
  currentIds: string[],
  target: Pick<TaskLabelItem, 'id' | 'groupKey'>,
  allLabels: Array<Pick<TaskLabelItem, 'id' | 'groupKey'>>
): string[] {
  if (currentIds.includes(target.id)) {
    return currentIds.filter(id => id !== target.id)
  }

  const targetGroup = normalizeKey(target.groupKey)
  if (!targetGroup) {
    return [...currentIds, target.id]
  }

  const groupById = new Map(allLabels.map(l => [l.id, normalizeKey(l.groupKey)]))
  const filtered = currentIds.filter(id => groupById.get(id) !== targetGroup)
  return [...filtered, target.id]
}

export function partitionLabelsByScope(labels: TaskLabelItem[]): {
  workspaceLabels: TaskLabelItem[]
  projectLabels: TaskLabelItem[]
} {
  const workspaceLabels: TaskLabelItem[] = []
  const projectLabels: TaskLabelItem[] = []
  for (const label of labels) {
    if (label.projectId || label.scope === 'project') {
      projectLabels.push(label)
    } else {
      workspaceLabels.push(label)
    }
  }
  return { workspaceLabels, projectLabels }
}

export function groupLabelsForPicker(labels: TaskLabelItem[], query = ''): LabelPickerGroup[] {
  const q = query.trim().toLowerCase()
  const filtered = q
    ? labels.filter(l =>
        l.name.toLowerCase().includes(q)
        || (l.groupName ?? '').toLowerCase().includes(q)
        || (l.groupKey ?? '').toLowerCase().includes(q)
        || (l.description ?? '').toLowerCase().includes(q)
      )
    : labels

  const sorted = filtered.slice().sort((a, b) =>
    a.sortOrder - b.sortOrder || a.name.localeCompare(b.name, 'zh-CN')
  )

  const groupMap = new Map<string, LabelPickerGroup>()
  const ungrouped: TaskLabelItem[] = []

  for (const item of sorted) {
    const gKey = normalizeKey(item.groupKey)
    if (!gKey) {
      ungrouped.push(item)
      continue
    }
    const existing = groupMap.get(gKey)
    if (existing) {
      existing.labels.push(item)
    } else {
      groupMap.set(gKey, {
        key: `group:${gKey}`,
        title: item.groupName?.trim() || item.groupKey?.trim() || gKey,
        exclusive: true,
        labels: [item]
      })
    }
  }

  const result = Array.from(groupMap.values())
  if (ungrouped.length > 0) {
    result.push({
      key: 'ungrouped',
      title: '普通标签',
      exclusive: false,
      labels: ungrouped
    })
  }
  return result
}

export function sliceVisibleLabels<T>(
  labels: readonly T[] | null | undefined,
  maxVisible = 2
): { visible: T[]; overflowCount: number } {
  if (!labels || labels.length === 0) {
    return { visible: [], overflowCount: 0 }
  }
  if (labels.length <= maxVisible) {
    return { visible: [...labels], overflowCount: 0 }
  }
  return {
    visible: labels.slice(0, maxVisible),
    overflowCount: labels.length - maxVisible
  }
}

export function formatHiddenLabelsTitle<T extends { name: string }>(
  labels: readonly T[] | null | undefined,
  maxVisible = 2
): string {
  if (!labels || labels.length <= maxVisible) {
    return ''
  }
  return labels.slice(maxVisible).map(l => l.name).join('、')
}
