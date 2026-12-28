import { describe, expect, it } from 'vitest'
import { resolveLoginRegistrationView, authErrorMessage } from '../app/utils/signupPolicy'
import {
  buildStarMapRequest,
  describeStarMapHint,
  formatSnapshotAge,
  parseStarMapRoute,
  refreshCooldownLeftSeconds,
  resolveStarMapMode,
  STARMAP_FORCE_REFRESH_COOLDOWN_MS
} from '../app/utils/starMapView'
import { buildStarMapQuery } from '../app/api/starmap'
import { buildStarMapCacheKey } from '../app/composables/useAtlasCache'
import { createEmptyStarMapGraph } from '../app/types/atlas'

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

  it('formats snapshot age and cooldown', () => {
    const now = Date.parse('2026-01-01T00:10:00Z')
    expect(formatSnapshotAge('2026-01-01T00:07:00Z', now)).toBe('3 分钟前')
    expect(formatSnapshotAge(null, now)).toBe('刚刚')
    expect(refreshCooldownLeftSeconds(null, now)).toBe(0)
    expect(refreshCooldownLeftSeconds(now - 5000, now)).toBe(10)
    expect(refreshCooldownLeftSeconds(now - STARMAP_FORCE_REFRESH_COOLDOWN_MS, now)).toBe(0)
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
