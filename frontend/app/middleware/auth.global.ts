const PUBLIC_PATHS = new Set(['/login', '/setup', '/auth/oidc/callback'])

// 客户端路由前置守卫：未持有本地会话凭据时直接同步跳转登录页，避免先渲染空工作台并发出 401 请求
export default defineNuxtRouteMiddleware((to) => {
  if (import.meta.server) {
    return
  }

  if (PUBLIC_PATHS.has(to.path)) {
    return
  }

  const api = useAtlasApi()
  const snap = api.authClient.snapshot()
  const hasAuth = Boolean(
    snap.accessToken
    || api.authClient.hasStoredRefreshToken()
    || api.activePrincipalId.value
  )

  if (!hasAuth) {
    return navigateTo(
      {
        path: '/login',
        query: { redirect: to.fullPath || '/' }
      },
      { replace: true }
    )
  }
})
