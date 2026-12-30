import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import { createMemoryOfflineAdapter, type OfflineKvAdapter, type OfflineStoreName } from '../app/utils/offlineDb'
import {
  classifyStorageKey,
  collectStorageInventory,
  isProtectedAuthKey,
  parseScopedRecordKey,
  READONLY_CACHE_STORES
} from '../app/utils/localStorageInspector'
import { PERSIST_PREFIX, SESSION_PREFIX } from '../app/utils/pagePersistence'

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

const PAGE_STATE_LOCAL_KEYS = new Set(['viewState', 'indexSession', 'lastRoute'])

function isPageStateStorageKey(key: string): boolean {
  if (key.startsWith(SESSION_PREFIX)) return true
  if (!key.startsWith(PERSIST_PREFIX)) return false
  const parsed = parseScopedRecordKey(key.slice(PERSIST_PREFIX.length))
  if (!parsed) return false
  return PAGE_STATE_LOCAL_KEYS.has(parsed.localKey)
}

async function simulateClearReadonlyCache(
  adapter: OfflineKvAdapter,
  webStorages: { local: Storage; session: Storage },
  opts: {
    userId: string
    workspaceId: string
    scope: 'current' | 'all'
    includePageStates?: boolean
  }
): Promise<number> {
  const targetStores: OfflineStoreName[] = opts.includePageStates
    ? [...READONLY_CACHE_STORES, 'pageStates']
    : [...READONLY_CACHE_STORES]

  let removed = 0
  for (const store of targetStores) {
    const records = await adapter.list(store)
    for (const rec of records) {
      if (opts.scope === 'current') {
        if (rec.userId !== opts.userId || rec.workspaceId !== opts.workspaceId) continue
      }
      await adapter.delete(store, rec.key)
      removed += 1
    }
  }

  if (opts.includePageStates) {
    for (const storage of [webStorages.local, webStorages.session]) {
      const toDelete: string[] = []
      for (let i = 0; i < storage.length; i += 1) {
        const key = storage.key(i)
        if (!key || isProtectedAuthKey(key)) continue
        if (!isPageStateStorageKey(key)) continue
        if (opts.scope === 'all') {
          toDelete.push(key)
          continue
        }
        const body = key.startsWith(PERSIST_PREFIX)
          ? key.slice(PERSIST_PREFIX.length)
          : key.slice(SESSION_PREFIX.length)
        const parsed = parseScopedRecordKey(body)
        if (parsed && parsed.userId === opts.userId && parsed.workspaceId === opts.workspaceId) {
          toDelete.push(key)
        }
      }
      for (const key of toDelete) {
        storage.removeItem(key)
      }
    }
  }

  return removed
}

describe('localStorageCache (/storage/cache)', () => {
  it('只读缓存分桶列表绝不包含 outbox、drafts 与 pageStates', () => {
    expect(READONLY_CACHE_STORES).toEqual([
      'metadata',
      'taskEntities',
      'taskDetails',
      'taskQueries',
      'starMaps'
    ])
    expect(READONLY_CACHE_STORES).not.toContain('outbox')
    expect(READONLY_CACHE_STORES).not.toContain('drafts')
    expect(READONLY_CACHE_STORES).not.toContain('pageStates')
  })

  it('过滤逻辑严格区分认证凭据、主题偏好、草稿与界面状态', () => {
    expect(isProtectedAuthKey('noa_atlas_refresh_token')).toBe(true)
    expect(isProtectedAuthKey('noa_atlas_refresh_expires_at')).toBe(true)
    expect(classifyStorageKey('noa_atlas_refresh_token')).toBe('auth')
    expect(classifyStorageKey('nuxt-color-mode')).toBe('preference')
    expect(classifyStorageKey('noa_atlas_theme_accent')).toBe('preference')
    expect(classifyStorageKey('noa-atlas:attachment-preview-mode')).toBe('preference')
    expect(classifyStorageKey(`${PERSIST_PREFIX}u1:w1:composerDraft`)).toBe('draft')
    expect(classifyStorageKey(`${PERSIST_PREFIX}u1:w1:taskDraft:t1`)).toBe('draft')
    expect(classifyStorageKey(`${PERSIST_PREFIX}u1:w1:viewState`)).toBe('pageState')
    expect(classifyStorageKey(`${SESSION_PREFIX}u1:w1:scroll`)).toBe('pageState')
  })

  it('清除当前工作区与全部工作区只读缓存时，严格保留 outbox、drafts、认证键与主题偏好', async () => {
    const adapter = createMemoryOfflineAdapter()
    const now = 1_700_000_000_000

    // 当前工作区只读缓存
    for (const store of READONLY_CACHE_STORES) {
      await adapter.put(store, {
        key: `u1:w1:item-${store}`,
        userId: 'u1',
        workspaceId: 'w1',
        value: { id: `item-${store}` },
        updatedAt: now,
        lastAccessedAt: now
      })
    }

    // 其他工作区只读缓存
    await adapter.put('taskDetails', {
      key: 'u1:w2:t99',
      userId: 'u1',
      workspaceId: 'w2',
      value: { id: 't99', displayKey: 'ENG-99', title: '其他工作区任务' },
      updatedAt: now,
      lastAccessedAt: now
    })

    // 两个工作区的 outbox 与 drafts
    await adapter.put('outbox', {
      key: 'u1:w1:ob1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { id: 'ob1', kind: 'createTask', status: 'pending', label: '待同步1', payload: {}, attempts: 0, createdAt: now, updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('outbox', {
      key: 'u1:w2:ob2',
      userId: 'u1',
      workspaceId: 'w2',
      value: { id: 'ob2', kind: 'addComment', status: 'failed', label: '待同步2', payload: {}, attempts: 1, createdAt: now, updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('drafts', {
      key: 'u1:w1:taskDraft:t1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { title: '草稿标题', dirtyFields: ['title'], updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('drafts', {
      key: 'u1:w2:composerDraft',
      userId: 'u1',
      workspaceId: 'w2',
      value: { title: '他区新建草稿', descriptionMd: '内容', projectId: 'p2' },
      updatedAt: now,
      lastAccessedAt: now
    })

    await adapter.put('pageStates', {
      key: 'u1:w1:viewState',
      userId: 'u1',
      workspaceId: 'w1',
      value: { filter: 'open' },
      updatedAt: now,
      lastAccessedAt: now
    })

    const local = createMemoryWebStorage({
      noa_atlas_refresh_token: 'SECRET_TOKEN',
      noa_atlas_refresh_expires_at: '2099-01-01',
      'nuxt-color-mode': 'dark',
      noa_atlas_theme_accent: 'indigo',
      [`${PERSIST_PREFIX}u1:w1:viewState`]: '{"filter":"open"}',
      [`${PERSIST_PREFIX}u1:w1:taskDraft:t1`]: '{"title":"草稿标题","dirtyFields":["title"]}'
    })
    const session = createMemoryWebStorage({
      [`${SESSION_PREFIX}u1:w1:scroll`]: '120'
    })

    // 1. 清除当前工作区只读缓存（含界面临时状态）
    const removedCurrent = await simulateClearReadonlyCache(
      adapter,
      { local, session },
      { userId: 'u1', workspaceId: 'w1', scope: 'current', includePageStates: true }
    )
    expect(removedCurrent).toBe(READONLY_CACHE_STORES.length + 1)

    // 当前工作区只读缓存已清空，其他工作区只读缓存仍在
    expect(await adapter.get('taskDetails', 'u1:w1:item-taskDetails')).toBeUndefined()
    expect(await adapter.get('taskDetails', 'u1:w2:t99')).toBeDefined()

    // 界面临时状态已清理，但认证、主题偏好与草稿均完好
    expect(local.getItem(`${PERSIST_PREFIX}u1:w1:viewState`)).toBeNull()
    expect(session.getItem(`${SESSION_PREFIX}u1:w1:scroll`)).toBeNull()
    expect(local.getItem('noa_atlas_refresh_token')).toBe('SECRET_TOKEN')
    expect(local.getItem('nuxt-color-mode')).toBe('dark')
    expect(local.getItem('noa_atlas_theme_accent')).toBe('indigo')
    expect(local.getItem(`${PERSIST_PREFIX}u1:w1:taskDraft:t1`)).toBeTruthy()
    expect(await adapter.get('outbox', 'u1:w1:ob1')).toBeDefined()
    expect(await adapter.get('drafts', 'u1:w1:taskDraft:t1')).toBeDefined()

    // 2. 清除全部工作区只读缓存
    const removedAll = await simulateClearReadonlyCache(
      adapter,
      { local, session },
      { userId: 'u1', workspaceId: 'w1', scope: 'all', includePageStates: false }
    )
    expect(removedAll).toBe(1)
    expect(await adapter.get('taskDetails', 'u1:w2:t99')).toBeUndefined()

    // 其他工作区的 outbox 与 drafts 仍完好
    expect(await adapter.get('outbox', 'u1:w2:ob2')).toBeDefined()
    expect(await adapter.get('drafts', 'u1:w2:composerDraft')).toBeDefined()

    const inv = await collectStorageInventory(
      { userId: 'u1', workspaceId: 'w1' },
      { adapter, localStorage: local, sessionStorage: session, caches: null, navigatorStorage: null }
    )
    expect(inv.currentOutbox).toHaveLength(1)
    expect(inv.currentTaskDrafts).toHaveLength(1)
    expect(inv.otherWorkspaces[0]?.outboxCount).toBe(1)
    expect(inv.otherWorkspaces[0]?.draftCount).toBe(1)
    expect(inv.otherWorkspaces[0]?.readonlyCacheCount).toBe(0)
  })

  it('单条移除 taskDetails 不会误删同任务的未提交草稿与 outbox', async () => {
    const adapter = createMemoryOfflineAdapter()
    const now = 1_700_000_000_000

    await adapter.put('taskDetails', {
      key: 'u1:w1:t1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { id: 't1', displayKey: 'ATL-1', title: '测试任务' },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('drafts', {
      key: 'u1:w1:taskDraft:t1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { title: '本地未提交修改', dirtyFields: ['title'], updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })
    await adapter.put('outbox', {
      key: 'u1:w1:ob-t1',
      userId: 'u1',
      workspaceId: 'w1',
      value: { id: 'ob-t1', kind: 'updateTask', status: 'pending', label: '更新 ATL-1', payload: { taskId: 't1' }, attempts: 0, createdAt: now, updatedAt: now },
      updatedAt: now,
      lastAccessedAt: now
    })

    // 模拟 removeCachedTaskDetail('t1')
    await adapter.delete('taskDetails', 'u1:w1:t1')

    expect(await adapter.get('taskDetails', 'u1:w1:t1')).toBeUndefined()
    expect(await adapter.get('drafts', 'u1:w1:taskDraft:t1')).toBeDefined()
    expect(await adapter.get('outbox', 'u1:w1:ob-t1')).toBeDefined()
  })

  it('cache.vue 满足页面职责与行数约束', () => {
    const pagePath = resolve(import.meta.dirname, '../app/pages/storage/cache.vue')
    const content = readFileSync(pagePath, 'utf-8')
    const lines = content.split('\n').length

    expect(lines).toBeLessThanOrEqual(800)
    expect(content).toContain('<LocalStorageShell')
    expect(content).toContain('TASK_DETAIL_MAX_ENTRIES')
    expect(content).toContain('clearPwaShellCacheAndReload')
    expect(content).not.toContain('wipeAllLocalDataPreservingAuth')
  })
})
