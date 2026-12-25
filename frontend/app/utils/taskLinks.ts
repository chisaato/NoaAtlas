import type {
  TaskLinkDirection,
  TaskLinkSemantics,
  TaskLinkTypeItem
} from '~/types/atlas'

export interface LinkOptionItem {
  label: string
  value: string
  linkTypeKey: string
  direction: TaskLinkDirection
  semantics: TaskLinkSemantics
  color: string
}

export function buildLinkOptionItems(linkTypes: TaskLinkTypeItem[]): LinkOptionItem[] {
  const active = linkTypes
    .filter(t => t.isEnabled)
    .slice()
    .sort((a, b) => a.sortOrder - b.sortOrder || a.key.localeCompare(b.key))

  const items: LinkOptionItem[] = []
  for (const t of active) {
    if (t.semantics === 'Symmetric') {
      items.push({
        label: t.outwardLabel,
        value: `${t.key}:Symmetric`,
        linkTypeKey: t.key,
        direction: 'Symmetric',
        semantics: t.semantics,
        color: t.color
      })
      continue
    }

    items.push({
      label: t.outwardLabel,
      value: `${t.key}:Outward`,
      linkTypeKey: t.key,
      direction: 'Outward',
      semantics: t.semantics,
      color: t.color
    })

    if (t.inwardLabel && t.inwardLabel !== t.outwardLabel) {
      items.push({
        label: t.inwardLabel,
        value: `${t.key}:Inward`,
        linkTypeKey: t.key,
        direction: 'Inward',
        semantics: t.semantics,
        color: t.color
      })
    }
  }

  return items
}

export function parseLinkOptionValue(value: string): {
  linkTypeKey: string
  direction: TaskLinkDirection
} {
  const idx = value.lastIndexOf(':')
  if (idx <= 0) {
    return { linkTypeKey: value || 'blocks', direction: 'Outward' }
  }
  const linkTypeKey = value.slice(0, idx)
  const rawDir = value.slice(idx + 1)
  if (rawDir === 'Inward' || rawDir === 'Symmetric' || rawDir === 'Outward') {
    return { linkTypeKey, direction: rawDir }
  }
  return { linkTypeKey, direction: 'Outward' }
}

export function getLinkArrow(direction: TaskLinkDirection): string {
  if (direction === 'Inward') return '←'
  if (direction === 'Symmetric') return '↔'
  return '→'
}

export function getLinkSemanticsLabel(semantics: TaskLinkSemantics): string {
  switch (semantics) {
    case 'Blocking':
      return '阻塞（影响 Ready 与 DAG）'
    case 'Directed':
      return '有向顺序'
    case 'Symmetric':
      return '对称关联'
    case 'Duplicate':
      return '重复关系'
  }
}

export function buildTaskMarkdownLink(
  task: {
    id: string
    number: number
    shortKey?: string | null
    displayKey?: string | null
    title: string
  },
  origin: string
): string {
  const routeKey = task.shortKey?.trim()
    || (Number.isFinite(task.number) ? String(task.number) : task.displayKey?.trim().replace(/^#/, '') || task.id)
  const labelKey = task.displayKey?.trim() || task.shortKey?.trim() || `#${task.number}`
  const url = `${origin.replace(/\/$/, '')}/tasks/${encodeURIComponent(routeKey)}`
  return `[${labelKey} ${task.title}](${url})`
}
