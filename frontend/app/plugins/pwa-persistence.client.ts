import { detectStandalone } from '~/composables/usePwa'
import { isComposerDraftNonEmpty, readComposerDraft, readLastActiveRoute, readTaskDetailDraft, shouldRestorePwaRoute, writeLastActiveRoute } from '~/utils/pagePersistence'

const BOOT_MARKER_KEY = 'noa_atlas_runtime_booted'

export default defineNuxtPlugin(() => {
  if (typeof window === 'undefined') return

  const router = useRouter()
  const cache = useAtlasCache()

  let hasSessionBootMarker = false
  try {
    hasSessionBootMarker = Boolean(window.sessionStorage.getItem(BOOT_MARKER_KEY))
    window.sessionStorage.setItem(BOOT_MARKER_KEY, '1')
  } catch {
    // 忽略受限存储模式异常
  }

  function resolveTaskIdForPath(fullPath: string): string | undefined {
    const pathname = fullPath.split('?')[0]?.split('#')[0] ?? fullPath
    if (!pathname.startsWith('/tasks/') || pathname === '/tasks/new') return undefined
    const rawKey = decodeURIComponent(pathname.slice('/tasks/'.length).split('/')[0] ?? '')
    if (!rawKey) return undefined
    return cache.getCachedTaskDetailSync(rawKey)?.id ?? cache.getCachedTaskEntitySync(rawKey)?.id
  }

  function recordCurrentRoute() {
    const ns = cache.resolveNamespace()
    if (!ns) return
    const fullPath = router.currentRoute.value.fullPath
    writeLastActiveRoute(ns.userId, ns.workspaceId, {
      fullPath,
      taskId: resolveTaskIdForPath(fullPath)
    })
  }

  if (!hasSessionBootMarker && detectStandalone()) {
    const ns = cache.resolveNamespace()
    const currentFullPath = router.currentRoute.value.fullPath
    if (ns && currentFullPath === '/') {
      const savedRoute = readLastActiveRoute(ns.userId, ns.workspaceId)
      const hasComposerDraft = isComposerDraftNonEmpty(readComposerDraft(ns.userId, ns.workspaceId))
      const taskDraft = savedRoute?.taskId ? readTaskDetailDraft(ns.userId, ns.workspaceId, savedRoute.taskId) : null
      const hasTaskDetailDraft = Boolean(taskDraft && taskDraft.dirtyFields.length > 0)
      const target = shouldRestorePwaRoute({
        isStandalone: true,
        currentFullPath,
        hasSessionBootMarker: false,
        savedRoute,
        hasComposerDraft,
        hasTaskDetailDraft
      })
      if (target) {
        void router.replace(target)
      }
    }
  }

  router.afterEach(() => {
    recordCurrentRoute()
  })

  window.addEventListener('pagehide', recordCurrentRoute)
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'hidden') {
      recordCurrentRoute()
    }
  })
})
