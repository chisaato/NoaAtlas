import type { AuthSessionResponse, AuthUserInfo } from '~/types/atlas'

export type RefreshStatus = 'refreshed' | 'unauthorized' | 'transient'

export interface AuthTokenSnapshot {
  accessToken: string | null
  accessExpiresAt: number | null
  refreshToken: string | null
  refreshExpiresAt: number | null
  user: AuthUserInfo | null
  generation: number
}

export type AuthSessionClearReason = 'logout' | 'expired'

export interface AuthBroadcastMessage {
  type: 'session-updated' | 'session-cleared'
  reason?: AuthSessionClearReason
  generation: number
  accessToken?: string
  accessExpiresAt?: number
  refreshToken?: string
  refreshExpiresAt?: number
  user?: AuthUserInfo | null
  senderId: string
}

export interface AuthStorageLike {
  getItem(key: string): string | null
  setItem(key: string, value: string): void
  removeItem(key: string): void
}

export interface BroadcastChannelLike {
  onmessage: ((event: { data: unknown }) => void) | null
  postMessage(message: unknown): void
  close(): void
}

export interface LockManagerLike {
  request<T>(name: string, callback: () => Promise<T>): Promise<T>
}

export interface AuthClientOptions {
  apiBaseUrl?: string
  fetchImpl?: typeof fetch
  storage?: AuthStorageLike | null
  locks?: LockManagerLike | null
  createChannel?: (name: string) => BroadcastChannelLike | null
  now?: () => number
  proactiveRefreshLeadMs?: number
  onSessionCleared?: (reason?: AuthSessionClearReason) => void
  onSessionUpdated?: (user: AuthUserInfo | null) => void
  devMockPrincipalId?: () => string | null
  getWorkspaceId?: () => string | null
}

const REFRESH_TOKEN_STORAGE_KEY = 'noa_atlas_refresh_token'
const REFRESH_EXPIRES_STORAGE_KEY = 'noa_atlas_refresh_expires_at'
const REFRESH_LOCK_NAME = 'noa-atlas-auth-refresh'
const BROADCAST_CHANNEL_NAME = 'noa-atlas-auth-sync'
const DEFAULT_LEAD_MS = 60_000

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null
}

export function extractApiErrorMessage(payload: unknown, fallback: string): string {
  if (!isRecord(payload)) {
    return fallback
  }

  if (typeof payload.error === 'string' && payload.error.trim()) {
    return payload.error.trim()
  }
  if (isRecord(payload.error) && typeof payload.error.message === 'string' && payload.error.message.trim()) {
    return payload.error.message.trim()
  }

  if (isRecord(payload.errors) && !Array.isArray(payload.errors)) {
    const parts: string[] = []
    for (const [field, value] of Object.entries(payload.errors)) {
      const messages = Array.isArray(value)
        ? value.filter((m): m is string => typeof m === 'string' && m.trim() !== '')
        : typeof value === 'string' && value.trim()
          ? [value.trim()]
          : []
      for (const message of messages) {
        parts.push(field ? `${field}: ${message}` : message)
      }
    }
    if (parts.length > 0) {
      return parts.join('；')
    }
  }

  for (const key of ['detail', 'title', 'message'] as const) {
    if (typeof payload[key] === 'string' && payload[key].trim()) {
      return payload[key].trim()
    }
  }

  return fallback
}

export class AtlasApiError extends Error {
  readonly status: number
  readonly body: unknown
  readonly code?: string

  constructor(message: string, status: number, body: unknown) {
    super(message)
    this.name = 'AtlasApiError'
    this.status = status
    this.body = body
    this.code = isRecord(body) && typeof body.code === 'string' ? body.code : undefined
  }
}

export class AuthTransientError extends Error {
  constructor(message = '认证服务暂时不可用，请稍后重试。') {
    super(message)
    this.name = 'AuthTransientError'
  }
}

function getDefaultStorage(): AuthStorageLike | null {
  if (typeof window === 'undefined') return null
  try {
    return window.localStorage
  } catch {
    return null
  }
}

function getDefaultLocks(): LockManagerLike | null {
  if (typeof navigator === 'undefined') return null
  const maybeLocks = (navigator as Navigator & { locks?: LockManagerLike }).locks
  return maybeLocks && typeof maybeLocks.request === 'function' ? maybeLocks : null
}

function getDefaultChannel(name: string): BroadcastChannelLike | null {
  if (typeof BroadcastChannel === 'undefined') return null
  try {
    return new BroadcastChannel(name) as unknown as BroadcastChannelLike
  } catch {
    return null
  }
}

function parseTimestamp(iso: string | null | undefined): number | null {
  if (!iso) return null
  const ms = Date.parse(iso)
  return Number.isFinite(ms) ? ms : null
}

export interface AuthRequestInit extends RequestInit {
  retryOnUnauthorized?: boolean
}

function isAuthRefreshBypassPath(path: string): boolean {
  const pathname = path.split('?')[0] ?? path
  return (
    pathname === '/api/auth/logout'
    || pathname.startsWith('/api/auth/login')
    || pathname.startsWith('/api/auth/register')
    || pathname.startsWith('/api/auth/refresh')
    || pathname.startsWith('/api/auth/config')
    || pathname.startsWith('/api/auth/oidc/exchange')
    || pathname.startsWith('/api/auth/oidc/link-existing')
    || pathname.startsWith('/api/auth/oidc/create-user')
  )
}

export function createAtlasAuthClient(options: AuthClientOptions = {}) {
  const apiBaseUrl = (options.apiBaseUrl ?? '').trim().replace(/\/+$/, '')
  const fetchImpl = options.fetchImpl ?? ((input, init) => fetch(input, init))
  const storage = options.storage !== undefined ? options.storage : getDefaultStorage()
  const locks = options.locks !== undefined ? options.locks : getDefaultLocks()
  const now = options.now ?? (() => Date.now())
  const leadMs = options.proactiveRefreshLeadMs ?? DEFAULT_LEAD_MS
  const senderId = `${now()}-${Math.random().toString(36).slice(2, 10)}`

  let accessToken: string | null = null
  let accessExpiresAt: number | null = null
  let refreshToken: string | null = storage?.getItem(REFRESH_TOKEN_STORAGE_KEY) ?? null
  let refreshExpiresAt: number | null = parseTimestamp(storage?.getItem(REFRESH_EXPIRES_STORAGE_KEY))
  let user: AuthUserInfo | null = null
  let generation = 0
  let inFlightRefresh: Promise<RefreshStatus> | null = null
  let refreshTimer: ReturnType<typeof setTimeout> | null = null
  let listenersAttached = false

  const channel: BroadcastChannelLike | null = options.createChannel
    ? options.createChannel(BROADCAST_CHANNEL_NAME)
    : getDefaultChannel(BROADCAST_CHANNEL_NAME)

  function resolveUrl(path: string): string {
    if (/^https?:\/\//i.test(path)) {
      return path
    }
    const normalizedPath = path.startsWith('/') ? path : `/${path}`
    return apiBaseUrl ? `${apiBaseUrl}${normalizedPath}` : normalizedPath
  }

  function clearTimer() {
    if (refreshTimer !== null) {
      clearTimeout(refreshTimer)
      refreshTimer = null
    }
  }

  function scheduleProactiveRefresh() {
    clearTimer()
    if (typeof window === 'undefined' || !refreshToken || !accessExpiresAt) {
      return
    }
    const delay = Math.max(5_000, accessExpiresAt - now() - leadMs)
    refreshTimer = setTimeout(() => {
      void ensureFreshSession()
    }, delay)
  }

  function persistRefreshToken(token: string | null, expiresAtMs: number | null) {
    refreshToken = token
    refreshExpiresAt = expiresAtMs
    if (!storage) return
    try {
      if (token) {
        storage.setItem(REFRESH_TOKEN_STORAGE_KEY, token)
        if (expiresAtMs) {
          storage.setItem(REFRESH_EXPIRES_STORAGE_KEY, new Date(expiresAtMs).toISOString())
        }
      } else {
        storage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
        storage.removeItem(REFRESH_EXPIRES_STORAGE_KEY)
      }
    } catch {
      // 忽略受限存储模式异常
    }
  }

  function applySessionInternal(session: AuthSessionResponse, broadcast: boolean) {
    accessToken = session.accessToken
    accessExpiresAt = parseTimestamp(session.accessExpiresAt)
    const nextRefreshExp = parseTimestamp(session.refreshExpiresAt)
    persistRefreshToken(session.refreshToken, nextRefreshExp)
    user = session.user
    generation += 1
    scheduleProactiveRefresh()
    options.onSessionUpdated?.(user)

    if (broadcast && channel) {
      const msg: AuthBroadcastMessage = {
        type: 'session-updated',
        generation,
        accessToken: session.accessToken,
        accessExpiresAt: accessExpiresAt ?? undefined,
        refreshToken: session.refreshToken,
        refreshExpiresAt: nextRefreshExp ?? undefined,
        user: session.user,
        senderId
      }
      channel.postMessage(msg)
    }
  }

  function clearSessionInternal(broadcast: boolean, reason: AuthSessionClearReason = 'logout') {
    accessToken = null
    accessExpiresAt = null
    persistRefreshToken(null, null)
    user = null
    generation += 1
    clearTimer()
    options.onSessionCleared?.(reason)

    if (broadcast && channel) {
      const msg: AuthBroadcastMessage = {
        type: 'session-cleared',
        reason,
        generation,
        senderId
      }
      channel.postMessage(msg)
    }
  }

  if (channel) {
    channel.onmessage = (event) => {
      const data = event.data as Partial<AuthBroadcastMessage> | null
      if (!data || data.senderId === senderId) return

      if (data.type === 'session-updated' && data.accessToken && data.refreshToken) {
        accessToken = data.accessToken
        accessExpiresAt = typeof data.accessExpiresAt === 'number' ? data.accessExpiresAt : null
        persistRefreshToken(data.refreshToken, typeof data.refreshExpiresAt === 'number' ? data.refreshExpiresAt : null)
        user = data.user ?? user
        generation = Math.max(generation + 1, data.generation ?? 0)
        scheduleProactiveRefresh()
        options.onSessionUpdated?.(user)
      } else if (data.type === 'session-cleared') {
        clearSessionInternal(false, data.reason === 'expired' ? 'expired' : 'logout')
      }
    }
  }

  async function doRefreshUnderLock(knownAccessBefore: string | null): Promise<RefreshStatus> {
    // 拿到跨标签页锁后先检查存储中的 Refresh Token 是否已被其他标签页更新，避免并发误触复用检测
    const storedRefresh = storage?.getItem(REFRESH_TOKEN_STORAGE_KEY) ?? refreshToken
    if (!storedRefresh) {
      return 'unauthorized'
    }

    if (accessToken && accessToken !== knownAccessBefore && accessExpiresAt && accessExpiresAt - now() > 5_000) {
      return 'refreshed'
    }

    refreshToken = storedRefresh
    let res: Response
    try {
      res = await fetchImpl(resolveUrl('/api/auth/refresh'), {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken: storedRefresh })
      })
    } catch {
      // 网络中断或后端重启瞬间连接被拒：保留本地 Refresh Token，返回 transient，绝不踢用户去登录页
      return 'transient'
    }

    if (res.status >= 500 || res.status === 429 || res.status === 408) {
      return 'transient'
    }

    if (res.status === 401 || res.status === 403) {
      clearSessionInternal(true, 'expired')
      return 'unauthorized'
    }

    if (!res.ok) {
      return 'transient'
    }

    let payload: AuthSessionResponse
    try {
      payload = (await res.json()) as AuthSessionResponse
    } catch {
      return 'transient'
    }

    if (!payload?.accessToken || !payload?.refreshToken) {
      return 'transient'
    }

    applySessionInternal(payload, true)
    return 'refreshed'
  }

  function refreshSession(): Promise<RefreshStatus> {
    if (inFlightRefresh) {
      return inFlightRefresh
    }

    const tokenBefore = accessToken
    const runner = async () => {
      if (locks) {
        return await locks.request(REFRESH_LOCK_NAME, () => doRefreshUnderLock(tokenBefore))
      }
      return await doRefreshUnderLock(tokenBefore)
    }

    inFlightRefresh = runner().finally(() => {
      inFlightRefresh = null
    })
    return inFlightRefresh
  }

  async function ensureFreshSession(): Promise<RefreshStatus> {
    const devPrincipal = options.devMockPrincipalId?.()
    if (devPrincipal) {
      return 'refreshed'
    }

    const storedRefresh = storage?.getItem(REFRESH_TOKEN_STORAGE_KEY) ?? refreshToken
    if (accessToken && (!accessExpiresAt || accessExpiresAt - now() > leadMs)) {
      return 'refreshed'
    }
    if (!storedRefresh) {
      return accessToken ? 'refreshed' : 'unauthorized'
    }
    return await refreshSession()
  }

  function attachWindowListeners() {
    if (typeof window === 'undefined' || listenersAttached) return
    listenersAttached = true
    const onWake = () => {
      if (typeof document !== 'undefined' && document.visibilityState === 'hidden') {
        return
      }
      if (refreshToken || storage?.getItem(REFRESH_TOKEN_STORAGE_KEY)) {
        if (!accessToken || !accessExpiresAt || accessExpiresAt - now() <= leadMs) {
          void refreshSession()
        }
      }
    }
    window.addEventListener('focus', onWake)
    document.addEventListener('visibilitychange', onWake)
  }

  async function authFetch(path: string, init?: AuthRequestInit): Promise<Response> {
    attachWindowListeners()
    const { retryOnUnauthorized = true, ...fetchInit } = init ?? {}
    const isBypass = isAuthRefreshBypassPath(path)

    const sendOnce = async () => {
      const headers = new Headers(fetchInit.headers)
      if (!headers.has('Content-Type') && fetchInit.body && !(fetchInit.body instanceof FormData)) {
        headers.set('Content-Type', 'application/json')
      }
      const devPrincipal = options.devMockPrincipalId?.()
      if (devPrincipal) {
        headers.set('X-Principal-Id', devPrincipal)
      } else if (accessToken && !headers.has('Authorization')) {
        headers.set('Authorization', `Bearer ${accessToken}`)
      }
      const workspaceId = options.getWorkspaceId?.()?.trim()
      if (workspaceId && !headers.has('X-Workspace-Id')) {
        headers.set('X-Workspace-Id', workspaceId)
      }
      return await fetchImpl(resolveUrl(path), {
        ...fetchInit,
        headers
      })
    }

    // 若内存无 Access Token 但本地存在 Refresh Token（如页面刚刷新），先静默换取
    if (!isBypass && retryOnUnauthorized && !accessToken && !options.devMockPrincipalId?.()) {
      const storedRefresh = storage?.getItem(REFRESH_TOKEN_STORAGE_KEY) ?? refreshToken
      if (storedRefresh) {
        const status = await refreshSession()
        if (status === 'transient') {
          throw new AuthTransientError()
        }
      }
    }

    const res = await sendOnce()
    if (res.status !== 401 || isBypass || !retryOnUnauthorized || options.devMockPrincipalId?.()) {
      return res
    }

    const hasRefresh = Boolean(storage?.getItem(REFRESH_TOKEN_STORAGE_KEY) ?? refreshToken)
    if (!hasRefresh) {
      return res
    }

    const refreshStatus = await refreshSession()
    if (refreshStatus === 'refreshed') {
      return await sendOnce()
    }
    if (refreshStatus === 'transient') {
      throw new AuthTransientError()
    }
    return res
  }

  async function requestJson<T>(path: string, init?: AuthRequestInit): Promise<T> {
    const res = await authFetch(path, init)
    if (!res.ok) {
      const text = await res.text()
      let body: unknown = null
      let isJson = false
      if (text) {
        try {
          body = JSON.parse(text)
          isJson = true
        } catch {
          // 非 JSON 错误体（网关/代理错误页等），按纯文本处理
        }
      }

      if (!isJson && text) {
        throw new AtlasApiError(text.trim().slice(0, 300), res.status, null)
      }

      throw new AtlasApiError(
        extractApiErrorMessage(body, `请求失败 (${res.status})`),
        res.status,
        body
      )
    }

    if (res.status === 204) {
      return undefined as T
    }

    return (await res.json()) as T
  }

  function snapshot(): AuthTokenSnapshot {
    return {
      accessToken,
      accessExpiresAt,
      refreshToken,
      refreshExpiresAt,
      user,
      generation
    }
  }

  function dispose() {
    clearTimer()
    channel?.close()
  }

  return {
    resolveUrl,
    authFetch,
    requestJson,
    refreshSession,
    ensureFreshSession,
    applySession: (session: AuthSessionResponse) => applySessionInternal(session, true),
    clearSession: () => clearSessionInternal(true, 'logout'),
    // 仅更新本地缓存的用户资料（不动令牌），并通知订阅方刷新 currentUser
    updateUser: (next: AuthSessionResponse['user']) => {
      user = next
      options.onSessionUpdated?.(user)
    },
    snapshot,
    hasStoredRefreshToken: () => Boolean(storage?.getItem(REFRESH_TOKEN_STORAGE_KEY) ?? refreshToken),
    attachWindowListeners,
    dispose
  }
}
