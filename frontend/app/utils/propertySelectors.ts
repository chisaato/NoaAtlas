import type { PrincipalItem, PrincipalKind, StateCategory } from '../types/atlas'

export const PROPERTY_SELECT_UI = {
  content: 'min-w-44 p-0',
  viewport: 'p-1 space-y-0.5',
  group: 'p-0 space-y-0.5',
  item: 'items-center min-h-9 px-2.5 py-1.5 text-sm gap-2.5 rounded-md',
  itemLeadingIcon: 'shrink-0 self-center',
  itemLabel: 'flex items-center leading-none',
  itemTrailing: 'inset-y-0 flex items-center'
} as const

export const STATE_SELECT_UI = {
  ...PROPERTY_SELECT_UI,
  content: 'min-w-48 p-0'
} as const

export const ASSIGNEE_NONE_VALUE = '__NONE__'

const AVATAR_PALETTE = [
  '#6366f1',
  '#3b82f6',
  '#0ea5e9',
  '#10b981',
  '#f59e0b',
  '#ec4899',
  '#8b5cf6',
  '#14b8a6'
] as const

export function getSafeStateColor(color?: string | null, category?: StateCategory | null): string {
  const trimmed = (color ?? '').trim()
  if (trimmed) return trimmed
  if (category === 'Closed') return '#10b981'
  if (category === 'Active') return '#f59e0b'
  return '#64748b'
}

export function buildStatePillStyle(color?: string | null, category?: StateCategory | null): Record<string, string> {
  const safe = getSafeStateColor(color, category)
  return {
    backgroundColor: `color-mix(in srgb, ${safe} 16%, transparent)`,
    borderColor: `color-mix(in srgb, ${safe} 36%, transparent)`
  }
}

export function getPrincipalAvatarColor(seed?: string | null): string {
  const raw = (seed ?? '').trim()
  if (!raw) return AVATAR_PALETTE[0]
  let hash = 0
  for (let i = 0; i < raw.length; i++) {
    hash = ((hash << 5) - hash + raw.charCodeAt(i)) | 0
  }
  return AVATAR_PALETTE[Math.abs(hash) % AVATAR_PALETTE.length] ?? AVATAR_PALETTE[0]
}

export function getPrincipalInitial(name?: string | null): string {
  const trimmed = (name ?? '').trim()
  return trimmed ? trimmed.slice(0, 1).toUpperCase() : '?'
}

export function getResolutionIconMeta(resolution?: string | null): { icon: string; colorClass: string } {
  switch (resolution) {
    case 'Completed':
    case 'Done':
      return { icon: 'i-lucide-check-circle-2', colorClass: 'text-emerald-500' }
    case 'NotPlanned':
    case 'WontDo':
      return { icon: 'i-lucide-ban', colorClass: 'text-amber-500' }
    case 'Duplicate':
      return { icon: 'i-lucide-copy', colorClass: 'text-indigo-500' }
    case 'CannotRepro':
      return { icon: 'i-lucide-help-circle', colorClass: 'text-rose-500' }
    case 'Canceled':
      return { icon: 'i-lucide-x-circle', colorClass: 'text-slate-400' }
    default:
      return { icon: 'i-lucide-circle-dot', colorClass: 'text-muted/70' }
  }
}

export interface AssigneeSelectOption {
  label: string
  value: string
  rawName: string
  username: string | null
  principalId: string | null
  kind: PrincipalKind | null
  isCurrentUser: boolean
  isUnassigned: boolean
}

/**
 * 构造负责人下拉列表：首位为「未指派」，其次将当前登录用户置顶并标注「（指派给我）」，其余按原序排列。
 */
export function buildAssigneeSelectItems(
  principals: readonly PrincipalItem[],
  currentPrincipalId?: string | null
): AssigneeSelectOption[] {
  const items: AssigneeSelectOption[] = [
    {
      label: '未指派',
      value: ASSIGNEE_NONE_VALUE,
      rawName: '未指派',
      username: null,
      principalId: null,
      kind: null,
      isCurrentUser: false,
      isUnassigned: true
    }
  ]

  const current = currentPrincipalId
    ? principals.find(p => p.id === currentPrincipalId) ?? null
    : null

  if (current) {
    items.push({
      label: `${current.displayName}（指派给我）`,
      value: current.id,
      rawName: current.displayName,
      username: current.username ?? null,
      principalId: current.id,
      kind: current.kind,
      isCurrentUser: true,
      isUnassigned: false
    })
  }

  for (const p of principals) {
    if (current && p.id === current.id) continue
    items.push({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id,
      rawName: p.displayName,
      username: p.username ?? null,
      principalId: p.id,
      kind: p.kind,
      isCurrentUser: false,
      isUnassigned: false
    })
  }

  return items
}

/**
 * 按姓名、@username、标签或「指派给我」关键词大小写不敏感过滤负责人列表。
 */
export function filterAssigneeSelectItems(
  items: readonly AssigneeSelectOption[],
  query: string
): AssigneeSelectOption[] {
  const q = query.trim().toLowerCase()
  if (!q) return [...items]
  const withoutAt = q.startsWith('@') ? q.slice(1) : q
  return items.filter((item) => {
    if (item.label.toLowerCase().includes(q)) return true
    if (item.rawName.toLowerCase().includes(q)) return true
    if (item.username) {
      const uname = item.username.toLowerCase()
      if (uname.includes(withoutAt) || `@${uname}`.includes(q)) return true
    }
    if (item.isCurrentUser && '指派给我'.includes(q)) return true
    return false
  })
}
