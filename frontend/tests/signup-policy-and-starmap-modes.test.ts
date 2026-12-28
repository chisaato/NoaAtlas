import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import { resolveLoginRegistrationView, authErrorMessage } from '../app/utils/signupPolicy'
import {
  applyStarMapSnapshotStatus,
  buildStarMapOverviewRefreshRequest,
  buildStarMapRequest,
  describeStarMapHint,
  describeStarMapSnapshotBanner,
  formatSnapshotAge,
  isStarMapSnapshotPending,
  parseStarMapRoute,
  resolveStarMapMode,
  shouldPollStarMapSnapshot,
  STARMAP_SNAPSHOT_POLL_INTERVAL_MS
} from '../app/utils/starMapView'
import { buildStarMapQuery } from '../app/api/starmap'
import { buildStarMapCacheKey } from '../app/composables/useAtlasCache'
import { createEmptyStarMapGraph, normalizeStarMapGraph } from '../app/types/atlas'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

const base = { rootTask: null, maxDepth: 2, maxFanout: 12, windowDays: 30, includeClosed: false }

describe('signup policy truth table', () => {
  it('maps policies to login view', () => {
    expect(resolveLoginRegistrationView('Disabled').showRegisterTab).toBe(false)
    expect(resolveLoginRegistrationView('Disabled').disabledHint).toBeTruthy()
    expect(resolveLoginRegistrationView('InviteOnly')).toMatchObject({ showRegisterTab: true, requireInviteCode: true })
    expect(resolveLoginRegistrationView('Open')).toMatchObject({ showRegisterTab: true, requireInviteCode: false })
  })

  it('translates known error codes', () => {
    const err = Object.assign(new Error('x'), { code: 'username_already_exists' })
    expect(authErrorMessage(err, 'fallback')).toContain('用户名')
    expect(authErrorMessage(new Error('boom'), 'fallback')).toBeTruthy()
  })
})

describe('starmap dual mode', () => {
  it('focus request ignores scope and window', () => {
    const req = buildStarMapRequest({ ...base, rootTask: 'ATLAS-1' }, { kind: 'project', id: 'p1' })
    expect(req).toMatchObject({ mode: 'focus', rootTask: 'ATLAS-1', maxDepth: 2, maxFanoutPerNode: 12 })
    expect(req.projectId).toBeUndefined()
    expect(req.windowDays).toBeUndefined()
    expect(resolveStarMapMode('ATLAS-1')).toBe('focus')
    expect(resolveStarMapMode(null)).toBe('overview')
  })

  it('overview request carries scope, window and forceRefresh', () => {
    const req = buildStarMapRequest({ ...base, includeClosed: true, windowDays: 7 }, { kind: 'cycle', id: 'c1' }, true)
    expect(req).toMatchObject({ mode: 'overview', cycleId: 'c1', includeClosed: true, windowDays: 7, forceRefresh: true })
    const qs = buildStarMapQuery(req)
    expect(qs).toContain('mode=overview')
    expect(qs).toContain('forceRefresh=true')
    expect(qs).toContain('windowDays=7')
  })

  it('cache key buckets by window only when closed included', () => {
    expect(buildStarMapCacheKey('project', 'p', false, 30)).toBe('project:p:active')
    expect(buildStarMapCacheKey('project', 'p', true, 7)).toBe('project:p:all:w7')
  })

  it('formats snapshot age and builds overview refresh payload without 15s cooldown', () => {
    const now = Date.parse('2026-01-01T00:10:00Z')
    expect(formatSnapshotAge('2026-01-01T00:07:00Z', now)).toBe('3 分钟前')
    expect(formatSnapshotAge(null, now)).toBe('刚刚')

    expect(buildStarMapOverviewRefreshRequest({ ...base, includeClosed: true, windowDays: 7 }, { kind: 'project', id: 'p1' }))
      .toEqual({ projectId: 'p1', includeClosed: true, windowDays: 7 })
    expect(buildStarMapOverviewRefreshRequest(base, { kind: 'cycle', id: 'c1' }))
      .toEqual({ cycleId: 'c1', includeClosed: false, windowDays: 30 })

    // 确认已彻底移除 15 秒冷却计时器与文案
    const utilSrc = readSource('app/utils/starMapView.ts')
    const barSrc = readSource('app/components/StarMapControlBar.vue')
    const viewSrc = readSource('app/composables/useStarMapView.ts')
    expect(utilSrc).not.toContain('STARMAP_FORCE_REFRESH_COOLDOWN_MS')
    expect(utilSrc).not.toContain('refreshCooldownLeftSeconds')
    expect(barSrc).not.toContain('cooldownLeft')
    expect(viewSrc).not.toContain('lastForceRefreshAt')
  })

  it('tracks persistent snapshot statuses (Queued/Running/Ready/Failed) and polling stop conditions', () => {
    expect(STARMAP_SNAPSHOT_POLL_INTERVAL_MS).toBe(3000)
    expect(isStarMapSnapshotPending('Queued')).toBe(true)
    expect(isStarMapSnapshotPending('Running')).toBe(true)
    expect(isStarMapSnapshotPending('Ready')).toBe(false)
    expect(isStarMapSnapshotPending('Failed')).toBe(false)
    expect(isStarMapSnapshotPending(null)).toBe(false)

    // 仅在 Overview 模式且状态为 Queued/Running 时轮询；离开星图/切 Focus/Ready/Failed 立刻停止
    expect(shouldPollStarMapSnapshot({ displayMode: 'starmap', rootTask: null, snapshotStatus: 'Queued' })).toBe(true)
    expect(shouldPollStarMapSnapshot({ displayMode: 'starmap', rootTask: null, snapshotStatus: 'Running' })).toBe(true)
    expect(shouldPollStarMapSnapshot({ displayMode: 'starmap', rootTask: null, snapshotStatus: 'Ready' })).toBe(false)
    expect(shouldPollStarMapSnapshot({ displayMode: 'starmap', rootTask: null, snapshotStatus: 'Failed' })).toBe(false)
    expect(shouldPollStarMapSnapshot({ displayMode: 'starmap', rootTask: 'ATLAS-1', snapshotStatus: 'Running' })).toBe(false)
    expect(shouldPollStarMapSnapshot({ displayMode: 'list', rootTask: null, snapshotStatus: 'Running' })).toBe(false)

    const existing = normalizeStarMapGraph({
      nodes: [{ id: 'n-1' }] as unknown as ReturnType<typeof createEmptyStarMapGraph>['nodes'],
      edges: [],
      snapshotStatus: 'Ready',
      snapshotCompletedAt: '2026-01-01T00:00:00Z'
    })
    const queued = applyStarMapSnapshotStatus(existing, {
      snapshotId: 'snap-1',
      scopeKey: 'ws:p1',
      status: 'Queued',
      requestedAt: '2026-01-01T00:05:00Z',
      startedAt: null,
      completedAt: '2026-01-01T00:00:00Z',
      error: null,
      hasPayload: true
    })
    // 重算期间保留既有节点不白屏
    expect(queued.nodes).toHaveLength(1)
    expect(queued.snapshotStatus).toBe('Queued')
    expect(describeStarMapSnapshotBanner(queued)).toMatchObject({
      tone: 'info',
      status: 'Queued'
    })

    const running = { ...queued, snapshotStatus: 'Running' as const }
    expect(describeStarMapSnapshotBanner(running)).toMatchObject({
      tone: 'info',
      status: 'Running'
    })

    const failed = { ...queued, snapshotStatus: 'Failed' as const, snapshotError: 'PostgreSQL timeout' }
    expect(describeStarMapSnapshotBanner(failed)).toMatchObject({
      tone: 'error',
      status: 'Failed',
      detail: 'PostgreSQL timeout'
    })

    const ready = { ...queued, snapshotStatus: 'Ready' as const }
    expect(describeStarMapSnapshotBanner(ready)).toBeNull()
    expect(describeStarMapSnapshotBanner({ ...running, mode: 'focus' })).toBeNull()

    const feedSrc = readSource('app/composables/useWorkspaceTaskFeed.ts')
    expect(feedSrc).toContain('refreshStarMapOverview')
    expect(feedSrc).toContain('onBeforeUnmount(stopStarMapPolling)')
  })

  it('describes hints', () => {
    const focus = { ...createEmptyStarMapGraph(), mode: 'focus' as const, omittedFanoutCount: 5 }
    expect(describeStarMapHint(focus, true).text).toContain('已折叠 5 个并行关联节点')
    const truncated = { ...createEmptyStarMapGraph(), truncated: true, totalNodeCount: 900, appliedMaxNodes: 500, omittedClosedCount: 3 }
    const hint = describeStarMapHint(truncated, false)
    expect(hint.tone).toBe('warning')
    expect(hint.text).toContain('已省略 3 个已关闭任务')
  })

  it('parses deep link', () => {
    expect(parseStarMapRoute({ view: 'starmap', rootTask: 'ATLAS-9' })).toEqual({ rootTask: 'ATLAS-9', wantsStarMap: true })
    expect(parseStarMapRoute({})).toEqual({ rootTask: null, wantsStarMap: false })
  })
})
