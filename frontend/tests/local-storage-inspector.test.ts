import { describe, expect, it } from 'vitest'
import { createMemoryOfflineAdapter } from '../app/utils/offlineDb'
import {
  classifyStorageKey,
  collectStorageInventory,
  estimateByteSize,
  formatBytes,
  isNoaStorageKey,
  isProtectedAuthKey,
  parseScopedRecordKey
} from '../app/utils/localStorageInspector'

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

describe('localStorageInspector', () => {
  it('硬识别并脱敏认证凭据键', () => {
    expect(isProtectedAuthKey('noa_atlas_refresh_token')).toBe(true)
    expect(isProtectedAuthKey('noa_atlas_refresh_expires_at')).toBe(true)
    expect(isProtectedAuthKey('custom_secret_key')).toBe(true)
    expect(isProtectedAuthKey('noa_atlas_workspace_id')).toBe(false)
    expect(isProtectedAuthKey('noa_atlas_persist:u1:w1:composerDraft')).toBe(false)

    expect(classifyStorageKey('noa_atlas_refresh_token')).toBe('auth')
    expect(classifyStorageKey('noa_atlas_persist:u1:w1:composerDraft')).toBe('draft')
    expect(classifyStorageKey('noa_atlas_persist:u1:w1:viewState')).toBe('pageState')
    expect(classifyStorageKey('nuxt-color-mode')).toBe('preference')
    expect(isNoaStorageKey('nuxt-color-mode')).toBe(true)
  })

  it('正确估算字节大小与格式化展示', () => {
    expect(estimateByteSize('abc')).toBe(3)
    expect(formatBytes(0)).toBe('0 B')
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1536)).toBe('1.5 KB')
    expect(parseScopedRecordKey('u1:w1:taskDraft:t1')).toEqual({
      userId: 'u1',
      workspaceId: 'w1',
      localKey: 'taskDraft:t1'
    })
  })

  it('盘点当前与跨工作区数据，且绝不暴露认证凭据明文', async () => {
    const adapter = createMemoryOfflineAdapter()
    const now = 1_700_000_000_000

    await adapter.put('outbox', {
      key: 'u1:w1:ob1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { id: 'ob1', kind: 'createTask', status: 'pending', label: '新建测试', payload: { tempId: 'local-1', title: '新建测试' }, attempts: 0, createdAt: now, updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })

    await adapter.put('outbox', {
      key: 'u1:w2:ob2',
      userId: 'u1',
      workspaceId: 'w2',
      value: { id: 'ob2', kind: 'addComment', status: 'failed', label: '他区评论', payload: { taskId: 't2', contentMd: 'hi' }, attempts: 1, createdAt: now, updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })

    await adapter.put('drafts', {
      key: 'u1:w1:taskDraft:t1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { title: '未提交标题', dirtyFields: ['title'], updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })

    await adapter.put('taskDetails', {
      key: 'u1:w2:t9',
      userId: 'u1',
      workspaceId: 'w2',
      value: { id: 't9', title: '缓存任务' },
      updatedAt: now,
      lastAccessedAt: now
    })

    const local = createMemoryWebStorage({
      noa_atlas_refresh_token: 'SUPER_SECRET_REFRESH_TOKEN',
      noa_atlas_refresh_expires_at: '2099-01-01',
      'noa_atlas_persist:u1:w1:composerDraft': JSON.stringify({
        title: '草稿新建',
        descriptionMd: '草稿正文',
        projectId: 'p1',
        priority: 'Medium',
        cycleId: '__none__',
        emoji: '__none__',
        labelIds: [],
        continuousAdd: false
      }),
      unrelated_key: 'ignored'
    })

    const inv = await collectStorageInventory(
      {
        userId: 'u1',
        workspaceId: 'w1',
        workspaceNames: { w1: '主工作区', w2: '副工作区' }
      },
      {
        adapter,
        localStorage: local,
        sessionStorage: createMemoryWebStorage(),
        caches: null,
        navigatorStorage: {
          estimate: async () => ({ usage: 2048, quota: 1024 * 1024 }),
          persisted: async () => true
        } as unknown as StorageManager
      }
    )

    expect(inv.quota).toEqual({ usage: 2048, quota: 1024 * 1024, persisted: true })
    expect(inv.currentOutbox).toHaveLength(1)
    expect(inv.currentComposerDraft?.title).toBe('草稿新建')
    expect(inv.currentTaskDrafts).toHaveLength(1)
    expect(inv.currentTaskDrafts[0]?.taskId).toBe('t1')

    expect(inv.otherWorkspaces).toHaveLength(1)
    expect(inv.otherWorkspaces[0]).toMatchObject({
      workspaceId: 'w2',
      workspaceName: '副工作区',
      outboxCount: 1,
      readonlyCacheCount: 1
    })

    const tokenEntry = inv.localStorageEntries.find(e => e.key === 'noa_atlas_refresh_token')
    expect(tokenEntry?.masked).toBe(true)
    expect(tokenEntry?.rawValue).toBeNull()
    expect(JSON.stringify(inv)).not.toContain('SUPER_SECRET_REFRESH_TOKEN')
    expect(inv.localStorageEntries.some(e => e.key === 'unrelated_key')).toBe(false)
    expect(inv.protectedAuthKeyCount).toBe(2)
  })
})
