import { AtlasApiError, AuthTransientError } from './authClient'

export function isUnauthorizedError(err: unknown): boolean {
  return err instanceof AtlasApiError && err.status === 401
}

export function isTransientAuthError(err: unknown): boolean {
  return err instanceof AuthTransientError
}

export interface RouterLike {
  replace: (to: string) => unknown
}

export interface RouteLike {
  fullPath: string
}

/**
 * 统一处理页面级认证异常：401 回跳登录并保留当前完整路径，瞬态故障静默交由全局横幅处理。
 * 返回 true 表示异常已消费，调用方无需再弹错误 Toast。
 */
export async function handleAuthPageError(
  err: unknown,
  router: RouterLike,
  route: RouteLike
): Promise<boolean> {
  if (isUnauthorizedError(err)) {
    const redirect = route.fullPath || '/'
    await router.replace(`/login?redirect=${encodeURIComponent(redirect)}`)
    return true
  }
  if (isTransientAuthError(err)) {
    return true
  }
  return false
}
