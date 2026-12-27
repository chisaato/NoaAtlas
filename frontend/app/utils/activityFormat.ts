import { CATEGORY_META, PRIORITY_META, RESOLUTION_META } from '../types/atlas'

export interface ActivityLike {
  action: string
  field?: string | null
  oldValue?: string | null
  newValue?: string | null
  detailMd?: string | null
  isAgentSummary?: boolean
  actorKind?: 'Human' | 'Agent' | null
  coAuthorType?: string | null
  coAuthorName?: string | null
}

const UUID_REGEX = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

const FIELD_LABELS: Record<string, string> = {
  title: '标题',
  description: '正文描述',
  descriptionMd: '正文描述',
  state: '状态',
  stateId: '状态',
  priority: '优先级',
  assignee: '负责人',
  assigneePrincipalId: '负责人',
  resolution: '完结原因',
  shortKey: '短 ID',
  project: '所属项目',
  projectId: '所属项目',
  parent: '父任务',
  subtask: '子任务',
  cycle: '周期',
  labels: '标签'
}

// 按字段分开从单一真相源（atlas.ts 枚举元数据）派生中文标签，避免 None 等同名枚举值互相覆盖
const PRIORITY_LABELS: Record<string, string> = Object.fromEntries(
  Object.entries(PRIORITY_META).map(([k, v]) => [k, v.label])
)
const RESOLUTION_LABELS: Record<string, string> = Object.fromEntries(
  Object.entries(RESOLUTION_META).map(([k, v]) => [k, v.label])
)
const CATEGORY_LABELS: Record<string, string> = Object.fromEntries(
  Object.entries(CATEGORY_META).map(([k, v]) => [k, v.label])
)

function isUuidLike(raw: string | null | undefined): boolean {
  return Boolean(raw && UUID_REGEX.test(raw.trim()))
}

function localizeValue(raw: string | null | undefined, field?: string | null): string {
  if (!raw || !raw.trim()) return '空'
  if (field === 'priority') return PRIORITY_LABELS[raw] ?? raw
  if (field === 'resolution') return RESOLUTION_LABELS[raw] ?? raw
  if (field === 'state' || field === 'stateId') return CATEGORY_LABELS[raw] ?? raw
  return CATEGORY_LABELS[raw] ?? PRIORITY_LABELS[raw] ?? RESOLUTION_LABELS[raw] ?? raw
}

/**
 * 解析动态记录的 AI / 协同执行者展示名（借鉴 Git Co-Authored-By）。
 * 返回 null 表示纯人类直接操作。
 */
export function getCoAuthorLabel(
  act: Pick<ActivityLike, 'coAuthorName' | 'coAuthorType' | 'isAgentSummary' | 'actorKind'>
): string | null {
  const explicit = act.coAuthorName?.trim()
  if (explicit) return explicit
  if (act.isAgentSummary) return 'AI'
  if (act.actorKind === 'Agent') return 'Agent'
  return null
}

/**
 * 判断该条动态是否为独立评论。
 */
export function isCommentActivity(act: Pick<ActivityLike, 'action'>): boolean {
  return act.action === 'COMMENTED'
}

/**
 * 判断该条动态是否包含可渲染的 Markdown 正文（评论或带收口摘要的状态变更）。
 */
export function hasActivityDetail(act: Pick<ActivityLike, 'detailMd'>): boolean {
  return Boolean(act.detailMd?.trim())
}

/**
 * 将后端 TaskActivity 动作与字段变化翻译为简洁自然的中文单行描述。
 */
export function formatActivitySummary(act: Pick<ActivityLike, 'action' | 'field' | 'oldValue' | 'newValue'>): string {
  switch (act.action) {
    case 'CREATED':
      return '创建了任务'
    case 'STATE_CHANGED':
      if (act.oldValue || act.newValue) {
        return `将状态从「${localizeValue(act.oldValue)}」改为「${localizeValue(act.newValue)}」`
      }
      return '更新了任务状态'
    case 'MOVED_PROJECT':
      if (act.newValue) {
        return `变更了所属项目（新编号 ${act.newValue}）`
      }
      return '变更了所属项目'
    case 'RENAMED_KEY':
      if (act.oldValue && act.newValue) {
        return `将任务编号从 ${act.oldValue} 修改为 ${act.newValue}`
      }
      return '修改了任务编号'
    case 'LINKED': {
      const relation = act.field?.trim()
      if (relation && act.newValue && !isUuidLike(act.newValue)) {
        return `建立了「${relation}」关联：${act.newValue}`
      }
      if (relation) {
        return `建立了「${relation}」关联`
      }
      if (act.newValue && !isUuidLike(act.newValue)) {
        return `建立了关联：${act.newValue}`
      }
      return '建立了任务关联'
    }
    case 'UNLINKED': {
      const relation = act.field?.trim()
      if (relation && act.oldValue && !isUuidLike(act.oldValue)) {
        return `移除了「${relation}」关联：${act.oldValue}`
      }
      if (relation) {
        return `移除了「${relation}」关联`
      }
      if (act.oldValue && !isUuidLike(act.oldValue)) {
        return `移除了关联：${act.oldValue}`
      }
      return '移除了任务关联'
    }
    case 'COMMENTED':
      return '发表了评论'
    case 'LABELS_CHANGED': {
      const oldText = act.oldValue?.trim()
      const newText = act.newValue?.trim()
      if (oldText && newText) {
        return `将标签从「${oldText}」更新为「${newText}」`
      }
      if (newText) {
        return `添加了标签「${newText}」`
      }
      if (oldText) {
        return `移除了标签「${oldText}」`
      }
      return '更新了任务标签'
    }
    case 'UPDATED': {
      if (act.field === 'description' || act.field === 'descriptionMd') {
        return '更新了正文描述'
      }
      if (act.field === 'subtask') {
        return act.newValue ? `添加了子任务 ${act.newValue}` : '添加了子任务'
      }
      if (act.field === 'parent') {
        if (!act.newValue) return '移除了父任务'
        return isUuidLike(act.newValue) ? '变更了父任务' : `将父任务设为 ${act.newValue}`
      }
      if (act.field === 'cycle') {
        if (act.newValue && !act.oldValue) return `加入周期「${act.newValue}」`
        if (act.oldValue && !act.newValue) return `移出周期「${act.oldValue}」`
      }
      if (act.field === 'project') {
        if (act.newValue && !act.oldValue) return `挂载到项目「${act.newValue}」`
        if (act.oldValue && !act.newValue) return `从项目「${act.oldValue}」取消挂载`
      }
      const fieldLabel = act.field ? (FIELD_LABELS[act.field] ?? act.field) : '属性'
      if (act.oldValue || act.newValue) {
        return `将${fieldLabel}从「${localizeValue(act.oldValue, act.field)}」改为「${localizeValue(act.newValue, act.field)}」`
      }
      return `更新了${fieldLabel}`
    }
    default:
      if (act.field && (act.oldValue || act.newValue)) {
        const fieldLabel = FIELD_LABELS[act.field] ?? act.field
        return `更新了${fieldLabel}（${localizeValue(act.oldValue, act.field)} → ${localizeValue(act.newValue, act.field)}）`
      }
      return act.action
  }
}

function pad2(n: number): string {
  return String(n).padStart(2, '0')
}

/**
 * 按用户本地时区格式化完整时间戳（YYYY-MM-DD HH:mm:ss）。
 */
export function formatLocalTimestamp(iso: string): string {
  const ts = Date.parse(iso)
  if (Number.isNaN(ts)) {
    return iso.slice(0, 19).replace('T', ' ')
  }
  const d = new Date(ts)
  return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())} ${pad2(d.getHours())}:${pad2(d.getMinutes())}:${pad2(d.getSeconds())}`
}

/**
 * 格式化相对时间（刚刚 / N 分钟前 / N 小时前 / N 天前 / 本地 MM-DD HH:mm）。
 */
export function formatRelativeTime(iso: string, nowMs: number = Date.now()): string {
  const ts = Date.parse(iso)
  if (Number.isNaN(ts)) {
    return iso.slice(0, 16).replace('T', ' ')
  }
  const diffSec = Math.floor((nowMs - ts) / 1000)
  if (diffSec < 45) return '刚刚'
  const diffMin = Math.floor(diffSec / 60)
  if (diffMin < 60) return `${diffMin} 分钟前`
  const diffHour = Math.floor(diffMin / 60)
  if (diffHour < 24) return `${diffHour} 小时前`
  const diffDay = Math.floor(diffHour / 24)
  if (diffDay < 7) return `${diffDay} 天前`
  const d = new Date(ts)
  return `${pad2(d.getMonth() + 1)}-${pad2(d.getDate())} ${pad2(d.getHours())}:${pad2(d.getMinutes())}`
}
