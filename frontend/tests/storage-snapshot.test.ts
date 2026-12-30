import { describe, expect, it } from 'vitest'
import { createMemoryOfflineAdapter } from '../app/utils/offlineDb'
import {
  applyStorageSnapshotImport,
  buildStorageSnapshot,
  inspectStorageSnapshot,
  SNAPSHOT_SCHEMA_VERSION
} from '../app/utils/storageSnapshot'

function createMemoryWebStorage(initial: Record<string, string> = {}): Storage {
  const map = new Map<string, string>(Object.entries(initial))
  return {
    get length() {
      return map.size
    },
    clear() {
      map.clear()
    },
    getItem(key: string) {
      return map.get(key) ?? null
    },
    key(index: number) {
      return Array.from(map.keys())[index] ?? null
    },
    removeItem(key: string) {
      map.delete(key)
    },
    setItem(key: string, value: string) {
      map.set(key, value)
    }
  }
}

describe('storageSnapshot', () => {
  it('导出快照严格排除认证凭据键并支持工作区范围与分类过滤', async () => {
    const adapter = createMemoryOfflineAdapter()
    const now = 1_700_000_000_000

    await adapter.put('outbox', {
      key: 'u1:w1:ob1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { id: 'ob1', label: '当前工作区任务' },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('outbox', {
      key: 'u1:w2:ob2',
      userId: 'u1',
      workspaceId: 'w2',
      value: { id: 'ob2', label: '其他工作区任务' },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('taskDetails', {
      key: 'u1:w1:t1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { id: 't1', title: '只读缓存' },
      updatedAt: now,
      lastAccessedAt: now
    })

    const local = createMemoryWebStorage({
      noa_atlas_refresh_token: 'SECRET_REFRESH_TOKEN',
      noa_atlas_refresh_expires_at: '2099-01-01T00:00:00Z',
      noa_atlas_custom_auth_secret: 'SHOULD_NEVER_EXPORT',
      'noa_atlas_persist:u1:w1:composerDraft': JSON.stringify({ title: 'w1 草稿' }),
      'noa_atlas_persist:u1:w2:composerDraft': JSON.stringify({ title: 'w2 草稿' }),
      'noa_atlas_persist:u1:w1:viewState': JSON.stringify({ displayMode: 'list' })
    })
    const session = createMemoryWebStorage({
      noa_atlas_session_token: 'SESSION_SECRET',
      'noa_atlas_session:u1:w1:indexSession': JSON.stringify({ searchText: 'abc' })
    })

    const snapshot = await buildStorageSnapshot(
      {
        userId: 'u1',
        workspaceId: 'w1',
        scope: 'current_workspace',
        includedSections: ['outbox', 'drafts', 'pageStates']
      },
      { adapter, localStorage: local, sessionStorage: session }
    )

    expect(snapshot.schemaVersion).toBe(SNAPSHOT_SCHEMA_VERSION)
    expect(snapshot.indexedDb.outbox).toHaveLength(1)
    expect(snapshot.indexedDb.outbox?.[0]?.key).toBe('u1:w1:ob1')
    expect(snapshot.indexedDb.taskDetails).toBeUndefined()

    const exportedKeys = snapshot.webStorage.map(e => e.key)
    expect(exportedKeys).toContain('noa_atlas_persist:u1:w1:composerDraft')
    expect(exportedKeys).toContain('noa_atlas_persist:u1:w1:viewState')
    expect(exportedKeys).toContain('noa_atlas_session:u1:w1:indexSession')
    expect(exportedKeys).not.toContain('noa_atlas_persist:u1:w2:composerDraft')

    const serialized = JSON.stringify(snapshot)
    expect(serialized).not.toContain('noa_atlas_refresh_token')
    expect(serialized).not.toContain('noa_atlas_refresh_expires_at')
    expect(serialized).not.toContain('SECRET_REFRESH_TOKEN')
    expect(serialized).not.toContain('SHOULD_NEVER_EXPORT')
    expect(serialized).not.toContain('SESSION_SECRET')
  })

  it('拦截非法 JSON 与错误 schemaVersion', () => {
    const badJson = inspectStorageSnapshot('{not-valid-json', { userId: 'u1', workspaceId: 'w1' })
    expect(badJson.ok).toBe(false)
    expect(badJson.error).toContain('无效的 JSON')

    const wrongVersion = inspectStorageSnapshot(
      JSON.stringify({ schemaVersion: 99, indexedDb: {}, webStorage: [] }),
      { userId: 'u1', workspaceId: 'w1' }
    )
    expect(wrongVersion.ok).toBe(false)
    expect(wrongVersion.error).toContain('不支持的快照版本')
  })

  it('预检剥离人工注入的认证键并拒绝在导入时写入', async () => {
    const injectedPayload = JSON.stringify({
      schemaVersion: 1,
      exportedAt: '2026-12-30T00:00:00.000Z',
      scope: 'current_workspace',
      includedSections: ['outbox', 'drafts'],
      source: { userId: 'u1', workspaceId: 'w1' },
      indexedDb: {
        outbox: [
          {
            key: 'noa_atlas_auth_secret',
            userId: 'u1',
            workspaceId: 'w1',
            value: { evil: true },
            updatedAt: 100,
            lastAccessedAt: 100
          },
          {
            key: 'u1:w1:ob1',
            userId: 'u1',
            workspaceId: 'w1',
            value: { id: 'ob1' },
            updatedAt: 100,
            lastAccessedAt: 100
          }
        ]
      },
      webStorage: [
        { area: 'localStorage', key: 'noa_atlas_refresh_token', value: 'HIJACKED' },
        { area: 'localStorage', key: 'custom_password_key', value: '123456' },
        { area: 'localStorage', key: 'noa_atlas_persist:u1:w1:composerDraft', value: '{"title":"ok"}' }
      ]
    })

    const inspected = inspectStorageSnapshot(injectedPayload, { userId: 'u1', workspaceId: 'w1' })
    expect(inspected.ok).toBe(true)
    expect(inspected.strippedProtectedKeysCount).toBe(3)
    expect(inspected.counts.outbox).toBe(1)
    expect(inspected.counts.webStorage).toBe(1)

    const adapter = createMemoryOfflineAdapter()
    const local = createMemoryWebStorage({ noa_atlas_refresh_token: 'ORIGINAL_SAFE_TOKEN' })
    const session = createMemoryWebStorage()

    const result = await applyStorageSnapshotImport(
      inspected.snapshot!,
      { currentNamespace: { userId: 'u1', workspaceId: 'w1' } },
      { adapter, localStorage: local, sessionStorage: session }
    )

    expect(result.importedCount).toBe(2)
    expect(local.getItem('noa_atlas_refresh_token')).toBe('ORIGINAL_SAFE_TOKEN')
    expect(local.getItem('custom_password_key')).toBeNull()
    expect(await adapter.get('outbox', 'noa_atlas_auth_secret')).toBeUndefined()
  })

  it('正确区分 merge_skip 与 merge_overwrite 策略', async () => {
    const adapter = createMemoryOfflineAdapter()
    await adapter.put('drafts', {
      key: 'u1:w1:composerDraft',
      userId: 'u1',
      workspaceId: 'w1',
      value: { title: '本地现有草稿' },
      updatedAt: 200,
      lastAccessedAt: 200
    })

    const local = createMemoryWebStorage({
      'noa_atlas_persist:u1:w1:viewState': JSON.stringify({ displayMode: 'board' })
    })

    const incomingRaw = JSON.stringify({
      schemaVersion: 1,
      exportedAt: '2026-12-30T00:00:00.000Z',
      scope: 'current_workspace',
      includedSections: ['drafts', 'pageStates'],
      source: { userId: 'u1', workspaceId: 'w1' },
      indexedDb: {
        drafts: [
          {
            key: 'u1:w1:composerDraft',
            userId: 'u1',
            workspaceId: 'w1',
            value: { title: '快照新草稿' },
            updatedAt: 300,
            lastAccessedAt: 300
          }
        ]
      },
      webStorage: [
        {
          area: 'localStorage',
          key: 'noa_atlas_persist:u1:w1:viewState',
          value: JSON.stringify({ displayMode: 'list' })
        }
      ]
    })

    const inspected = inspectStorageSnapshot(incomingRaw, { userId: 'u1', workspaceId: 'w1' })
    expect(inspected.ok).toBe(true)

    const skipRes = await applyStorageSnapshotImport(
      inspected.snapshot!,
      { currentNamespace: { userId: 'u1', workspaceId: 'w1' }, mode: 'merge_skip' },
      { adapter, localStorage: local, sessionStorage: createMemoryWebStorage() }
    )
    expect(skipRes.skippedCount).toBe(2)
    expect(skipRes.importedCount).toBe(0)
    expect((await adapter.get<{ title: string }>('drafts', 'u1:w1:composerDraft'))?.value.title).toBe('本地现有草稿')
    expect(local.getItem('noa_atlas_persist:u1:w1:viewState')).toContain('board')

    const overwriteRes = await applyStorageSnapshotImport(
      inspected.snapshot!,
      { currentNamespace: { userId: 'u1', workspaceId: 'w1' }, mode: 'merge_overwrite' },
      { adapter, localStorage: local, sessionStorage: createMemoryWebStorage() }
    )
    expect(overwriteRes.importedCount).toBe(2)
    expect(overwriteRes.skippedCount).toBe(0)
    expect((await adapter.get<{ title: string }>('drafts', 'u1:w1:composerDraft'))?.value.title).toBe('快照新草稿')
    expect(local.getItem('noa_atlas_persist:u1:w1:viewState')).toContain('list')
  })

  it('支持检测命名空间不匹配并 remapToCurrentNamespace', async () => {
    const raw = JSON.stringify({
      schemaVersion: 1,
      exportedAt: '2026-12-30T00:00:00.000Z',
      scope: 'current_workspace',
      includedSections: ['outbox', 'pageStates'],
      source: { userId: 'u_old', workspaceId: 'w_old' },
      indexedDb: {
        outbox: [
          {
            key: 'u_old:w_old:ob9',
            userId: 'u_old',
            workspaceId: 'w_old',
            value: { id: 'ob9' },
            updatedAt: 500,
            lastAccessedAt: 500
          }
        ]
      },
      webStorage: [
        {
          area: 'localStorage',
          key: 'noa_atlas_persist:u_old:w_old:viewState',
          value: JSON.stringify({ displayMode: 'starmap' })
        }
      ]
    })

    const inspected = inspectStorageSnapshot(raw, { userId: 'u_new', workspaceId: 'w_new' })
    expect(inspected.ok).toBe(true)
    expect(inspected.namespaceMismatch).toBe(true)
    expect(inspected.userMismatch).toBe(true)
    expect(inspected.workspaceMismatch).toBe(true)

    const adapter = createMemoryOfflineAdapter()
    const local = createMemoryWebStorage()
    const importRes = await applyStorageSnapshotImport(
      inspected.snapshot!,
      {
        currentNamespace: { userId: 'u_new', workspaceId: 'w_new' },
        remapToCurrentNamespace: true
      },
      { adapter, localStorage: local, sessionStorage: createMemoryWebStorage() }
    )

    expect(importRes.importedCount).toBe(2)
    expect(importRes.remappedCount).toBe(2)

    const remappedRecord = await adapter.get('outbox', 'u_new:w_new:ob9')
    expect(remappedRecord).toBeDefined()
    expect(remappedRecord?.userId).toBe('u_new')
    expect(remappedRecord?.workspaceId).toBe('w_new')
    expect(local.getItem('noa_atlas_persist:u_new:w_new:viewState')).toContain('starmap')
    expect(local.getItem('noa_atlas_persist:u_old:w_old:viewState')).toBeNull()
  })
})
