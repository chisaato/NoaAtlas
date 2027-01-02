import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  canLoadWorkspaceFeed,
  isSameWorkspaceId,
  isScopeValidForWorkspace,
  isWorkspaceMetaSynced,
  normalizeWorkspaceId
} from '../app/utils/workspaceScope'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

describe('workspaceScope', () => {
  const wsA = '0195a000-0000-7000-8000-00000000000a'
  const wsB = '0195a000-0000-7000-8000-00000000000b'
  const projA = { id: 'p-a', workspaceId: wsA }
  const projB = { id: 'p-b', workspaceId: wsB }
  const cycleB = { id: 'c-b' }

  it('normalizes and compares workspace IDs case-insensitively', () => {
    expect(normalizeWorkspaceId(`  ${wsA.toUpperCase()}  `)).toBe(wsA)
    expect(normalizeWorkspaceId('   ')).toBeNull()
    expect(isSameWorkspaceId(wsA.toUpperCase(), wsA)).toBe(true)
    expect(isSameWorkspaceId(wsA, wsB)).toBe(false)
    expect(isSameWorkspaceId(null, wsA)).toBe(false)
  })

  it('requires metaWorkspaceId to match activeWorkspaceId when loaded', () => {
    expect(isWorkspaceMetaSynced({ loaded: true, metaWorkspaceId: wsB, activeWorkspaceId: wsB })).toBe(true)
    expect(isWorkspaceMetaSynced({ loaded: true, metaWorkspaceId: wsB.toUpperCase(), activeWorkspaceId: wsB })).toBe(true)
    expect(isWorkspaceMetaSynced({ loaded: true, metaWorkspaceId: wsA, activeWorkspaceId: wsB })).toBe(false)
    expect(isWorkspaceMetaSynced({ loaded: false, metaWorkspaceId: wsB, activeWorkspaceId: wsB })).toBe(false)
    expect(isWorkspaceMetaSynced({ loaded: true, metaWorkspaceId: null, activeWorkspaceId: wsB })).toBe(false)
  })

  it('validates scope ownership against workspace projects and cycles', () => {
    expect(isScopeValidForWorkspace({
      scopeKind: 'project',
      scopeId: projB.id,
      workspaceId: wsB,
      projects: [projB],
      cycles: []
    })).toBe(true)

    expect(isScopeValidForWorkspace({
      scopeKind: 'project',
      scopeId: projA.id,
      workspaceId: wsB,
      projects: [projA],
      cycles: []
    })).toBe(false)

    expect(isScopeValidForWorkspace({
      scopeKind: 'project',
      scopeId: projA.id,
      workspaceId: wsB,
      projects: [],
      cycles: []
    })).toBe(false)

    expect(isScopeValidForWorkspace({
      scopeKind: 'cycle',
      scopeId: cycleB.id,
      workspaceId: wsB,
      projects: [],
      cycles: [cycleB]
    })).toBe(true)

    expect(isScopeValidForWorkspace({
      scopeKind: 'cycle',
      scopeId: 'missing-cycle',
      workspaceId: wsB,
      projects: [],
      cycles: [cycleB]
    })).toBe(false)
  })

  it('gates workspace feed loading on synced metadata and valid scope', () => {
    // 切换过程中 meta 仍属于 wsA，即使 focusRoot 存在也必须拦截
    expect(canLoadWorkspaceFeed({
      loaded: true,
      metaWorkspaceId: wsA,
      activeWorkspaceId: wsB,
      scopeKind: 'project',
      scopeId: projA.id,
      displayMode: 'starmap',
      focusRoot: 'ATLAS-1',
      projects: [projA],
      cycles: []
    })).toBe(false)

    // 切到空工作区时残留旧项目 ID 必须拦截
    expect(canLoadWorkspaceFeed({
      loaded: true,
      metaWorkspaceId: wsB,
      activeWorkspaceId: wsB,
      scopeKind: 'project',
      scopeId: projA.id,
      displayMode: 'list',
      focusRoot: null,
      projects: [],
      cycles: []
    })).toBe(false)

    // meta 同步后 focus 星图允许无 scopeId 加载
    expect(canLoadWorkspaceFeed({
      loaded: true,
      metaWorkspaceId: wsB,
      activeWorkspaceId: wsB,
      scopeKind: 'project',
      scopeId: undefined,
      displayMode: 'starmap',
      focusRoot: 'ATLAS-1',
      projects: [],
      cycles: []
    })).toBe(true)

    // meta 同步且 scope 属于当前工作区时放行
    expect(canLoadWorkspaceFeed({
      loaded: true,
      metaWorkspaceId: wsB,
      activeWorkspaceId: wsB,
      scopeKind: 'project',
      scopeId: projB.id,
      displayMode: 'list',
      focusRoot: null,
      projects: [projB],
      cycles: []
    })).toBe(true)
  })

  it('guards workspace switching flow against stale cross-workspace requests', () => {
    const wsSrc = readSource('app/composables/useAtlasWorkspace.ts')
    expect(wsSrc).toContain("useState<string | null>('atlas-meta-workspace-id'")
    expect(wsSrc).toContain('clearScopedWorkspaceState(workspaceId)')
    expect(wsSrc).toContain('!isSameWorkspaceId(metaWorkspaceId.value, wsId)')

    const switchIdx = wsSrc.indexOf('async function switchWorkspace(')
    const switchBlock = wsSrc.slice(switchIdx, switchIdx + 900)
    expect(switchBlock.indexOf('clearScopedWorkspaceState(workspaceId)')).toBeGreaterThan(-1)
    expect(switchBlock.indexOf('clearScopedWorkspaceState(workspaceId)')).toBeLessThan(
      switchBlock.indexOf('await router.push(')
    )

    const mutationsSrc = readSource('app/composables/useWorkspaceMutations.ts')
    expect(mutationsSrc).toContain('const navigated = await ws.switchWorkspace(workspaceId)')
    expect(mutationsSrc).toContain('if (!navigated && options.onWorkspaceSwitched)')

    const feedSrc = readSource('app/composables/useWorkspaceTaskFeed.ts')
    expect(feedSrc).toContain('canLoadWorkspaceFeed(')
    expect(feedSrc).toContain('if (!allowed) { clearFeedState(); return }')

    const indexSrc = readSource('app/pages/w/[wsId]/index.vue')
    expect(indexSrc).toContain('clearFeedState()')
    expect(indexSrc).toContain('if (!ws.isMetaSyncedForActiveWorkspace.value) return')
  })
})
