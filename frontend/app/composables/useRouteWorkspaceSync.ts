import { handleAuthPageError } from '~/utils/authError'
import { extractWorkspaceIdFromParam, getWorkspacePath } from '~/utils/workspaceRoutes'

export function useRouteWorkspaceSync(options?: {
  onSynced?: (wsId: string) => Promise<void> | void
  onError?: (err: unknown) => void
}) {
  const route = useRoute()
  const router = useRouter()
  const toast = useToast()
  const ws = useAtlasWorkspace()

  const routeWsId = computed(() => extractWorkspaceIdFromParam(route.params.wsId))

  async function syncRouteWorkspace(wsId: string | null = routeWsId.value) {
    if (!wsId) return false
    try {
      await ws.syncWorkspaceFromRoute(wsId)
      if (ws.workspaceAccessDenied.value && ws.workspaceAccessDenied.value.toLowerCase() === wsId.toLowerCase()) {
        const fallbackId = ws.activeWorkspaceId.value
        toast.add({
          title: '无法访问该工作区',
          description: '工作区不存在或当前账号无访问权限，已为您切换至默认工作区。',
          color: 'warning'
        })
        if (fallbackId && fallbackId.toLowerCase() !== wsId.toLowerCase()) {
          await router.replace(getWorkspacePath(fallbackId))
        }
        return false
      }
      await options?.onSynced?.(wsId)
      return true
    } catch (err) {
      if (await handleAuthPageError(err, router, route)) return false
      options?.onError?.(err)
      return false
    }
  }

  return {
    routeWsId,
    syncRouteWorkspace
  }
}
