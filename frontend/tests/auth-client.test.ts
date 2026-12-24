import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { describe, expect, it, vi } from 'vitest'
import {
  createAtlasAuthClient,
  AuthTransientError,
  type AuthStorageLike,
  type BroadcastChannelLike
} from '../app/utils/authClient'
import type { AuthSessionResponse } from '../app/types/atlas'

function createMemoryStorage(): AuthStorageLike {
  const data = new Map<string, string>()
  return {
    getItem: (k) => data.get(k) ?? null,
    setItem: (k, v) => {
      data.set(k, v)
    },
    removeItem: (k) => {
      data.delete(k)
    }
  }
}

function makeSession(idx: number, nowMs: number): AuthSessionResponse {
  return {
    accessToken: `access-${idx}`,
    accessExpiresAt: new Date(nowMs + 15 * 60_000).toISOString(),
    refreshToken: `refresh-${idx}`,
    refreshExpiresAt: new Date(nowMs + 30 * 24 * 60 * 60_000).toISOString(),
    user: {
      principalId: '01900000-0000-7000-8000-000000000001',
      username: 'alice',
      displayName: 'Alice',
      email: 'alice@noa.test',
      kind: 'Human',
      isInstanceAdmin: false,
      hasPassword: true,
      isDisabled: false
    }
  }
}

describe('authClient recovery and multi-tab sync', () => {
  it('merges concurrent 401 refreshes into a single refresh request and replays safely', async () => {
    const nowMs = Date.parse('2026-12-24T00:00:00Z')
    const storage = createMemoryStorage()
    let refreshCalls = 0
    let dataCallCount = 0

    const fetchImpl = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (url.endsWith('/api/auth/refresh')) {
        refreshCalls += 1
        await new Promise(r => setTimeout(r, 10))
        return new Response(JSON.stringify(makeSession(2, nowMs)), {
          status: 200,
          headers: { 'Content-Type': 'application/json' }
        })
      }

      dataCallCount += 1
      const auth = new Headers(init?.headers).get('Authorization')
      if (auth === 'Bearer access-2') {
        return new Response(JSON.stringify({ ok: true }), { status: 200 })
      }
      return new Response(JSON.stringify({ error: 'expired' }), { status: 401 })
    })

    const client = createAtlasAuthClient({
      apiBaseUrl: 'https://api.noa.test',
      fetchImpl,
      storage,
      locks: { request: async (_n, fn) => await fn() },
      createChannel: () => null,
      now: () => nowMs
    })

    client.applySession(makeSession(1, nowMs))

    const responses = await Promise.all([
      client.authFetch('/api/me'),
      client.authFetch('/api/projects'),
      client.authFetch('/api/tasks')
    ])

    expect(refreshCalls).toBe(1)
    expect(responses.every(r => r.status === 200)).toBe(true)
    expect(dataCallCount).toBe(6)
    client.dispose()
  })

  it('keeps local refresh token on 503/network transient error and recovers on next request', async () => {
    const nowMs = Date.parse('2026-12-24T00:00:00Z')
    const storage = createMemoryStorage()
    let phase: 'down' | 'up' = 'down'
    const cleared = vi.fn()

    const fetchImpl = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (url.endsWith('/api/auth/refresh')) {
        if (phase === 'down') {
          return new Response('restarting', { status: 503 })
        }
        return new Response(JSON.stringify(makeSession(2, nowMs)), {
          status: 200,
          headers: { 'Content-Type': 'application/json' }
        })
      }

      const auth = new Headers(init?.headers).get('Authorization')
      if (auth === 'Bearer access-2') {
        return new Response(JSON.stringify({ ok: true }), { status: 200 })
      }
      return new Response(null, { status: 401 })
    })

    const client = createAtlasAuthClient({
      fetchImpl,
      storage,
      locks: null,
      createChannel: () => null,
      now: () => nowMs,
      onSessionCleared: cleared
    })

    client.applySession(makeSession(1, nowMs))

    // 后端重启瞬间返回 503：必须抛 AuthTransientError，不清空 refreshToken，不触发登出
    await expect(client.authFetch('/api/me')).rejects.toBeInstanceOf(AuthTransientError)
    expect(cleared).not.toHaveBeenCalled()
    expect(client.hasStoredRefreshToken()).toBe(true)

    // 后端恢复后，无需整页刷新即可自动完成静默续期并成功
    phase = 'up'
    const recovered = await client.authFetch('/api/me')
    expect(recovered.status).toBe(200)
    expect(client.snapshot().accessToken).toBe('access-2')
    client.dispose()
  })

  it('clears session and broadcasts logout across tabs when refresh returns 401', async () => {
    const nowMs = Date.parse('2026-12-24T00:00:00Z')
    const storage = createMemoryStorage()
    const channels: BroadcastChannelLike[] = []
    const createChannel = (): BroadcastChannelLike => {
      const ch: BroadcastChannelLike = {
        onmessage: null,
        postMessage(msg) {
          for (const other of channels) {
            if (other !== ch && other.onmessage) {
              other.onmessage({ data: msg })
            }
          }
        },
        close() {}
      }
      channels.push(ch)
      return ch
    }

    const clearedA = vi.fn()
    const clearedB = vi.fn()

    const fetchImpl = vi.fn(async (input: RequestInfo | URL) => {
      if (String(input).endsWith('/api/auth/refresh')) {
        return new Response(JSON.stringify({ error: 'revoked' }), { status: 401 })
      }
      return new Response(null, { status: 401 })
    })

    const tabA = createAtlasAuthClient({
      fetchImpl,
      storage,
      locks: null,
      createChannel,
      now: () => nowMs,
      onSessionCleared: clearedA
    })
    const tabB = createAtlasAuthClient({
      fetchImpl,
      storage,
      locks: null,
      createChannel,
      now: () => nowMs,
      onSessionCleared: clearedB
    })

    tabA.applySession(makeSession(1, nowMs))
    expect(tabB.snapshot().accessToken).toBe('access-1')

    const status = await tabA.refreshSession()
    expect(status).toBe('unauthorized')
    expect(clearedA).toHaveBeenCalledTimes(1)
    expect(clearedB).toHaveBeenCalledTimes(1)
    expect(tabB.snapshot().accessToken).toBeNull()
    expect(tabA.hasStoredRefreshToken()).toBe(false)

    tabA.dispose()
    tabB.dispose()
  })

  it('prevents stale raw fetch calls outside authClient.ts', () => {
    const appDir = resolve(process.cwd(), 'app')
    const files: string[] = []

    const walk = (dir: string) => {
      for (const entry of readdirSync(dir)) {
        const full = join(dir, entry)
        const st = statSync(full)
        if (st.isDirectory()) {
          walk(full)
        } else if (/\.(ts|js|vue)$/.test(entry)) {
          files.push(full)
        }
      }
    }
    walk(appDir)

    const offenders: string[] = []
    for (const file of files) {
      if (file.endsWith('app/utils/authClient.ts')) continue
      const content = readFileSync(file, 'utf8')
      if (/\bfetch\s*\(/.test(content) || /\b\$fetch\s*\(/.test(content)) {
        offenders.push(file)
      }
    }

    expect(offenders).toEqual([])
  })

  it('bypasses refresh for /api/auth/logout but still refreshes for /api/auth/logout-all', async () => {
    const nowMs = Date.parse('2026-12-24T00:00:00Z')
    const storage = createMemoryStorage()
    storage.setItem('noa_atlas_refresh_token', 'refresh-1')
    let refreshCalls = 0

    const fetchImpl = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (url.endsWith('/api/auth/refresh')) {
        refreshCalls += 1
        return new Response(JSON.stringify(makeSession(2, nowMs)), {
          status: 200,
          headers: { 'Content-Type': 'application/json' }
        })
      }
      if (url.endsWith('/api/auth/logout')) {
        return new Response(null, { status: 401 })
      }
      const auth = new Headers(init?.headers).get('Authorization')
      if (auth === 'Bearer access-2') {
        return new Response(null, { status: 204 })
      }
      return new Response(null, { status: 401 })
    })

    const client = createAtlasAuthClient({
      apiBaseUrl: 'https://api.noa.test',
      fetchImpl,
      storage,
      locks: null,
      createChannel: () => null,
      now: () => nowMs
    })

    // 即使没有 accessToken 且返回 401，/api/auth/logout 也绝不触发 refresh
    const logoutRes = await client.authFetch('/api/auth/logout', { method: 'POST' })
    expect(logoutRes.status).toBe(401)
    expect(refreshCalls).toBe(0)

    // /api/auth/logout-all 不在豁免名单，仍会静默刷新
    const logoutAllRes = await client.authFetch('/api/auth/logout-all', { method: 'POST' })
    expect(logoutAllRes.status).toBe(204)
    expect(refreshCalls).toBe(1)

    client.dispose()
  })

  it('respects retryOnUnauthorized: false in authFetch and requestJson', async () => {
    const nowMs = Date.parse('2026-12-24T00:00:00Z')
    const storage = createMemoryStorage()
    let refreshCalls = 0

    const fetchImpl = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input)
      if (url.endsWith('/api/auth/refresh')) {
        refreshCalls += 1
        return new Response(JSON.stringify(makeSession(2, nowMs)), {
          status: 200,
          headers: { 'Content-Type': 'application/json' }
        })
      }
      return new Response(JSON.stringify({ error: 'unauthorized' }), { status: 401 })
    })

    const client = createAtlasAuthClient({
      apiBaseUrl: 'https://api.noa.test',
      fetchImpl,
      storage,
      locks: null,
      createChannel: () => null,
      now: () => nowMs
    })

    client.applySession(makeSession(1, nowMs))

    const res = await client.authFetch('/api/me', { retryOnUnauthorized: false })
    expect(res.status).toBe(401)
    expect(refreshCalls).toBe(0)

    await expect(client.requestJson('/api/me', { retryOnUnauthorized: false })).rejects.toThrow('unauthorized')
    expect(refreshCalls).toBe(0)

    client.dispose()
  })

  it('injects X-Workspace-Id header from getWorkspaceId unless explicitly provided', async () => {
    const nowMs = Date.parse('2026-12-24T00:00:00Z')
    const storage = createMemoryStorage()
    let currentWorkspaceId: string | null = 'ws-primary'
    const capturedHeaders: Array<string | null> = []

    const fetchImpl = vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      capturedHeaders.push(new Headers(init?.headers).get('X-Workspace-Id'))
      return new Response(JSON.stringify({ ok: true }), { status: 200 })
    })

    const client = createAtlasAuthClient({
      apiBaseUrl: 'https://api.noa.test',
      fetchImpl,
      storage,
      locks: null,
      createChannel: () => null,
      now: () => nowMs,
      getWorkspaceId: () => currentWorkspaceId
    })

    client.applySession(makeSession(1, nowMs))

    // 默认自动注入 getWorkspaceId 返回值
    await client.authFetch('/api/projects')
    // 显式传入 X-Workspace-Id 时不覆盖
    await client.authFetch('/api/projects', {
      headers: { 'X-Workspace-Id': 'ws-explicit' }
    })
    // 返回 null 时不注入
    currentWorkspaceId = null
    await client.authFetch('/api/projects')

    expect(capturedHeaders).toEqual(['ws-primary', 'ws-explicit', null])
    client.dispose()
  })
})
