import {
  STARMAP_DEFAULT_DEPTH,
  STARMAP_DEFAULT_FANOUT,
  STARMAP_DEFAULT_WINDOW_DAYS,
  parseStarMapRoute,
  resolveStarMapMode
} from '~/utils/starMapView'

/**
 * 星图双模式视图状态：rootTask 存在即 Focus（单任务关联·实时），否则 Overview（全览快照）。
 * 以 useState 共享，使控制条组件与数据拉取层无需经页面透传即可联动。
 */
export function useStarMapView() {
  const rootTask = useState<string | null>('atlas-starmap-root-task', () => null)
  const maxDepth = useState<number>('atlas-starmap-depth', () => STARMAP_DEFAULT_DEPTH)
  const maxFanout = useState<number>('atlas-starmap-fanout', () => STARMAP_DEFAULT_FANOUT)
  const windowDays = useState<number>('atlas-starmap-window', () => STARMAP_DEFAULT_WINDOW_DAYS)
  const includeClosed = useState<boolean>('atlas-starmap-include-closed', () => false)
  // 递增即请求一次带 forceRefresh 的重新拉取
  const refreshNonce = useState<number>('atlas-starmap-refresh-nonce', () => 0)
  const lastForceRefreshAt = useState<number | null>('atlas-starmap-last-refresh', () => null)

  const mode = computed(() => resolveStarMapMode(rootTask.value))

  function focusOn(taskKey: string) {
    rootTask.value = taskKey
  }

  function backToOverview() {
    rootTask.value = null
  }

  function requestForceRefresh() {
    lastForceRefreshAt.value = Date.now()
    refreshNonce.value += 1
  }

  // 消费路由深链 /?view=starmap&rootTask=KEY，返回是否需要切到星图
  function consumeRoute(query: Record<string, unknown>): boolean {
    const parsed = parseStarMapRoute(query)
    if (!parsed.wantsStarMap) return false
    rootTask.value = parsed.rootTask
    return true
  }

  return {
    rootTask,
    maxDepth,
    maxFanout,
    windowDays,
    includeClosed,
    refreshNonce,
    lastForceRefreshAt,
    mode,
    focusOn,
    backToOverview,
    requestForceRefresh,
    consumeRoute
  }
}
