import type {
  StarMapGraph,
  StarMapMode,
  StarMapOverviewRefreshRequest,
  StarMapSnapshotStatus,
  StarMapSnapshotStatusResponse
} from '../types/atlas'
import type { StarMapParams } from '../api/starmap'

export const STARMAP_DEPTH_OPTIONS = [1, 2, 3] as const
export const STARMAP_FANOUT_OPTIONS = [8, 12, 20] as const
export const STARMAP_WINDOW_OPTIONS: Array<{ label: string; value: number }> = [
  { label: '仅活跃', value: 0 },
  { label: '近 7 天', value: 7 },
  { label: '近 30 天', value: 30 },
  { label: '近 90 天', value: 90 }
]

export const STARMAP_DEFAULT_DEPTH = 2
export const STARMAP_DEFAULT_FANOUT = 12
export const STARMAP_DEFAULT_WINDOW_DAYS = 30
// 后台快照处于 Queued / Running 时的温和轮询间隔
export const STARMAP_SNAPSHOT_POLL_INTERVAL_MS = 3_000

export interface StarMapViewState {
  rootTask: string | null
  maxDepth: number
  maxFanout: number
  windowDays: number
  includeClosed: boolean
}

export interface StarMapScope {
  kind: 'project' | 'cycle' | string
  id: string
}

export function resolveStarMapMode(rootTask: string | null | undefined): StarMapMode {
  return rootTask ? 'focus' : 'overview'
}

// Focus：仅凭 rootTask 实时双向溯源，不受时间窗口/范围限制；Overview：按范围 + 窗口读取缓存快照
export function buildStarMapRequest(
  state: StarMapViewState,
  scope: StarMapScope | null,
  forceRefresh = false
): StarMapParams {
  if (state.rootTask) {
    return {
      mode: 'focus',
      rootTask: state.rootTask,
      maxDepth: state.maxDepth,
      maxFanoutPerNode: state.maxFanout,
      includeClosed: true
    }
  }
  const params: StarMapParams = {
    mode: 'overview',
    includeClosed: state.includeClosed,
    windowDays: state.windowDays
  }
  if (scope?.kind === 'project') params.projectId = scope.id
  else if (scope) params.cycleId = scope.id
  if (forceRefresh) params.forceRefresh = true
  return params
}

export function buildStarMapOverviewRefreshRequest(
  state: StarMapViewState,
  scope: StarMapScope | null
): StarMapOverviewRefreshRequest {
  const payload: StarMapOverviewRefreshRequest = {
    includeClosed: state.includeClosed,
    windowDays: state.windowDays
  }
  if (scope?.kind === 'project') payload.projectId = scope.id
  else if (scope) payload.cycleId = scope.id
  return payload
}

export function isStarMapSnapshotPending(status: StarMapSnapshotStatus | null | undefined): boolean {
  return status === 'Queued' || status === 'Running'
}

export function shouldPollStarMapSnapshot(options: {
  displayMode: string
  rootTask: string | null | undefined
  snapshotStatus: StarMapSnapshotStatus | null | undefined
}): boolean {
  return options.displayMode === 'starmap' && !options.rootTask && isStarMapSnapshotPending(options.snapshotStatus)
}

// 后台重算期间保留既有节点与边，仅更新持久化任务状态字段
export function applyStarMapSnapshotStatus(
  graph: StarMapGraph,
  statusRes: StarMapSnapshotStatusResponse
): StarMapGraph {
  return {
    ...graph,
    snapshotStatus: statusRes.status,
    snapshotRequestedAt: statusRes.requestedAt,
    snapshotStartedAt: statusRes.startedAt,
    snapshotCompletedAt: statusRes.completedAt,
    snapshotError: statusRes.error
  }
}

export interface StarMapSnapshotBanner {
  tone: 'info' | 'error'
  status: 'Queued' | 'Running' | 'Failed'
  text: string
  detail?: string | null
}

export function describeStarMapSnapshotBanner(graph: StarMapGraph): StarMapSnapshotBanner | null {
  if (graph.mode === 'focus') return null
  if (graph.snapshotStatus === 'Queued') {
    return {
      tone: 'info',
      status: 'Queued',
      text: '排队等待后台生成…（刷新页面进度不丢失）'
    }
  }
  if (graph.snapshotStatus === 'Running') {
    return {
      tone: 'info',
      status: 'Running',
      text: '后台计算快照中…（刷新页面进度不丢失）'
    }
  }
  if (graph.snapshotStatus === 'Failed') {
    return {
      tone: 'error',
      status: 'Failed',
      text: '后台快照生成失败',
      detail: graph.snapshotError || '后台任务执行异常，请重试。'
    }
  }
  return null
}

export function formatSnapshotAge(cachedAt: string | null | undefined, nowMs: number): string {
  if (!cachedAt) return '刚刚'
  const ts = Date.parse(cachedAt)
  if (Number.isNaN(ts)) return '刚刚'
  const sec = Math.max(0, Math.round((nowMs - ts) / 1000))
  if (sec < 10) return '刚刚'
  if (sec < 60) return `${sec} 秒前`
  const min = Math.floor(sec / 60)
  if (min < 60) return `${min} 分钟前`
  const hour = Math.floor(min / 60)
  if (hour < 24) return `${hour} 小时前`
  return `${Math.floor(hour / 24)} 天前`
}

export interface StarMapHint {
  tone: 'muted' | 'warning'
  text: string
}

// 面向顶部提示条的克制文案：优先级 截断 > 扇出折叠 > 已关闭省略 > 常规计数
export function describeStarMapHint(graph: StarMapGraph, includeClosed: boolean): StarMapHint {
  const shown = graph.nodes.length
  if (graph.mode === 'focus') {
    if (graph.omittedFanoutCount > 0) {
      return { tone: 'warning', text: `已折叠 ${graph.omittedFanoutCount} 个并行关联节点（每个节点最多展示 ${graph.maxFanoutPerNode ?? 12} 个）` }
    }
    if (graph.truncated) {
      return { tone: 'warning', text: `已展示 ${shown} / ${graph.totalNodeCount} 个关联节点（上限 ${graph.appliedMaxNodes}）` }
    }
    return { tone: 'muted', text: `共 ${shown} 个关联节点` }
  }
  if (graph.truncated) {
    const closed = !includeClosed && graph.omittedClosedCount > 0 ? ` · 已省略 ${graph.omittedClosedCount} 个已关闭任务` : ''
    return { tone: 'warning', text: `已聚焦前 ${shown} / ${graph.totalNodeCount} 个节点（上限 ${graph.appliedMaxNodes}）${closed}` }
  }
  if (!includeClosed && graph.omittedClosedCount > 0) {
    return { tone: 'muted', text: `已聚焦 ${shown} 个活跃节点 · 已省略 ${graph.omittedClosedCount} 个已关闭任务` }
  }
  return { tone: 'muted', text: `共展示 ${shown} 个${includeClosed ? '' : '活跃'}节点` }
}

// 解析 /?view=starmap&rootTask=KEY 深链
export function parseStarMapRoute(query: Record<string, unknown>): { rootTask: string | null; wantsStarMap: boolean } {
  const rootRaw = Array.isArray(query.rootTask) ? query.rootTask[0] : query.rootTask
  const rootTask = typeof rootRaw === 'string' && rootRaw.trim() ? rootRaw.trim() : null
  const viewRaw = Array.isArray(query.view) ? query.view[0] : query.view
  return { rootTask, wantsStarMap: viewRaw === 'starmap' || rootTask !== null }
}
