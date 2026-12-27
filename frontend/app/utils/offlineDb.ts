export const OFFLINE_DB_NAME = 'noa-atlas-offline'
export const OFFLINE_DB_VERSION = 1

export const OFFLINE_STORES = [
  'metadata',
  'taskEntities',
  'taskDetails',
  'taskQueries',
  'starMaps',
  'pageStates',
  'drafts',
  'outbox'
] as const

export type OfflineStoreName = typeof OFFLINE_STORES[number]

export const TASK_DETAIL_MAX_ENTRIES = 200
export const TASK_DETAIL_TTL_MS = 14 * 24 * 60 * 60 * 1000

export interface OfflineRecord<T = unknown> {
  key: string
  userId: string
  workspaceId: string
  value: T
  updatedAt: number
  lastAccessedAt: number
}

export interface OfflineKvAdapter {
  get<T = unknown>(store: OfflineStoreName, key: string): Promise<OfflineRecord<T> | undefined>
  put<T = unknown>(store: OfflineStoreName, record: OfflineRecord<T>): Promise<void>
  delete(store: OfflineStoreName, key: string): Promise<void>
  list<T = unknown>(store: OfflineStoreName): Promise<OfflineRecord<T>[]>
  listByNamespace?<T = unknown>(store: OfflineStoreName, userId: string, workspaceId: string): Promise<OfflineRecord<T>[]>
  listByUser?<T = unknown>(store: OfflineStoreName, userId: string): Promise<OfflineRecord<T>[]>
  clear(store: OfflineStoreName): Promise<void>
  clearAll(): Promise<void>
}

export function buildNamespacePrefix(userId: string, workspaceId: string): string {
  return `${userId}:${workspaceId}:`
}

export function buildScopedKey(userId: string, workspaceId: string, localKey: string): string {
  return `${buildNamespacePrefix(userId, workspaceId)}${localKey}`
}

export function createMemoryOfflineAdapter(): OfflineKvAdapter {
  const stores = new Map<OfflineStoreName, Map<string, OfflineRecord>>()
  for (const name of OFFLINE_STORES) {
    stores.set(name, new Map())
  }

  return {
    async get<T = unknown>(store: OfflineStoreName, key: string) {
      return stores.get(store)?.get(key) as OfflineRecord<T> | undefined
    },
    async put<T = unknown>(store: OfflineStoreName, record: OfflineRecord<T>) {
      stores.get(store)?.set(record.key, record)
    },
    async delete(store: OfflineStoreName, key: string) {
      stores.get(store)?.delete(key)
    },
    async list<T = unknown>(store: OfflineStoreName) {
      return Array.from(stores.get(store)?.values() ?? []) as OfflineRecord<T>[]
    },
    async clear(store: OfflineStoreName) {
      stores.get(store)?.clear()
    },
    async clearAll() {
      for (const map of stores.values()) {
        map.clear()
      }
    }
  }
}

function createIndexedDbAdapter(): OfflineKvAdapter {
  let dbPromise: Promise<IDBDatabase> | null = null

  function openDb(): Promise<IDBDatabase> {
    if (dbPromise) return dbPromise
    dbPromise = new Promise((resolve, reject) => {
      const request = window.indexedDB.open(OFFLINE_DB_NAME, OFFLINE_DB_VERSION)
      request.onupgradeneeded = () => {
        const db = request.result
        for (const name of OFFLINE_STORES) {
          if (!db.objectStoreNames.contains(name)) {
            const store = db.createObjectStore(name, { keyPath: 'key' })
            store.createIndex('by_user', 'userId', { unique: false })
            store.createIndex('by_namespace', ['userId', 'workspaceId'], { unique: false })
            store.createIndex('by_last_accessed', 'lastAccessedAt', { unique: false })
          }
        }
      }
      request.onsuccess = () => {
        const db = request.result
        db.onversionchange = () => {
          db.close()
          dbPromise = null
        }
        resolve(db)
      }
      request.onerror = () => {
        dbPromise = null
        reject(request.error ?? new Error('打开 IndexedDB 失败'))
      }
    })
    return dbPromise
  }

  async function runTx<T>(
    storeName: OfflineStoreName,
    mode: IDBTransactionMode,
    executor: (store: IDBObjectStore) => IDBRequest<T>
  ): Promise<T> {
    const db = await openDb()
    return new Promise((resolve, reject) => {
      const tx = db.transaction(storeName, mode)
      const store = tx.objectStore(storeName)
      const req = executor(store)
      req.onsuccess = () => resolve(req.result)
      req.onerror = () => reject(req.error ?? new Error(`IndexedDB ${storeName} 操作失败`))
    })
  }

  return {
    async get<T = unknown>(store: OfflineStoreName, key: string) {
      return runTx(store, 'readonly', s => s.get(key)) as Promise<OfflineRecord<T> | undefined>
    },
    async put<T = unknown>(store: OfflineStoreName, record: OfflineRecord<T>) {
      await runTx(store, 'readwrite', s => s.put(record))
    },
    async delete(store: OfflineStoreName, key: string) {
      await runTx(store, 'readwrite', s => s.delete(key))
    },
    async list<T = unknown>(store: OfflineStoreName) {
      return runTx(store, 'readonly', s => s.getAll()) as Promise<OfflineRecord<T>[]>
    },
    async listByNamespace<T = unknown>(store: OfflineStoreName, userId: string, workspaceId: string) {
      return runTx(store, 'readonly', s => s.index('by_namespace').getAll([userId, workspaceId])) as Promise<OfflineRecord<T>[]>
    },
    async listByUser<T = unknown>(store: OfflineStoreName, userId: string) {
      return runTx(store, 'readonly', s => s.index('by_user').getAll(userId)) as Promise<OfflineRecord<T>[]>
    },
    async clear(store: OfflineStoreName) {
      await runTx(store, 'readwrite', s => s.clear())
    },
    async clearAll() {
      const db = await openDb()
      await new Promise<void>((resolve, reject) => {
        const tx = db.transaction([...OFFLINE_STORES], 'readwrite')
        for (const name of OFFLINE_STORES) {
          tx.objectStore(name).clear()
        }
        tx.oncomplete = () => resolve()
        tx.onerror = () => reject(tx.error ?? new Error('清空 IndexedDB 失败'))
      })
    }
  }
}

let activeAdapter: OfflineKvAdapter | null = null
const fallbackMemory = createMemoryOfflineAdapter()

export function setOfflineDbAdapter(adapter: OfflineKvAdapter | null) {
  activeAdapter = adapter
}

export function getOfflineDbAdapter(): OfflineKvAdapter {
  if (activeAdapter) return activeAdapter
  if (typeof window !== 'undefined' && typeof window.indexedDB !== 'undefined') {
    activeAdapter = createIndexedDbAdapter()
    return activeAdapter
  }
  return fallbackMemory
}

async function withSafeFallback<T>(op: (adapter: OfflineKvAdapter) => Promise<T>, fallback: T): Promise<T> {
  const adapter = getOfflineDbAdapter()
  try {
    return await op(adapter)
  } catch {
    if (adapter !== fallbackMemory) {
      try {
        return await op(fallbackMemory)
      } catch {
        return fallback
      }
    }
    return fallback
  }
}

export async function readOfflineRecord<T>(
  store: OfflineStoreName,
  userId: string,
  workspaceId: string,
  localKey: string,
  touchAccess = false,
  now = Date.now()
): Promise<OfflineRecord<T> | undefined> {
  const key = buildScopedKey(userId, workspaceId, localKey)
  const rec = await withSafeFallback(a => a.get<T>(store, key), undefined)
  if (!rec) return undefined
  if (touchAccess) {
    const touched: OfflineRecord<T> = { ...rec, lastAccessedAt: now }
    void withSafeFallback(a => a.put(store, touched), undefined)
    return touched
  }
  return rec
}

export async function writeOfflineRecord<T>(
  store: OfflineStoreName,
  userId: string,
  workspaceId: string,
  localKey: string,
  value: T,
  now = Date.now()
): Promise<OfflineRecord<T>> {
  const record: OfflineRecord<T> = {
    key: buildScopedKey(userId, workspaceId, localKey),
    userId,
    workspaceId,
    value,
    updatedAt: now,
    lastAccessedAt: now
  }
  await withSafeFallback(a => a.put(store, record), undefined)
  return record
}

export async function deleteOfflineRecord(
  store: OfflineStoreName,
  userId: string,
  workspaceId: string,
  localKey: string
): Promise<void> {
  const key = buildScopedKey(userId, workspaceId, localKey)
  await withSafeFallback(a => a.delete(store, key), undefined)
}

export async function listOfflineRecordsByNamespace<T>(
  store: OfflineStoreName,
  userId: string,
  workspaceId: string
): Promise<OfflineRecord<T>[]> {
  return withSafeFallback(async (a) => {
    if (a.listByNamespace) {
      return a.listByNamespace<T>(store, userId, workspaceId)
    }
    const all = await a.list<T>(store)
    return all.filter(r => r.userId === userId && r.workspaceId === workspaceId)
  }, [] as OfflineRecord<T>[])
}

export async function pruneTaskDetailsLru(
  userId: string,
  workspaceId: string,
  opts?: { maxEntries?: number; ttlMs?: number; now?: number }
): Promise<number> {
  const maxEntries = opts?.maxEntries ?? TASK_DETAIL_MAX_ENTRIES
  const ttlMs = opts?.ttlMs ?? TASK_DETAIL_TTL_MS
  const now = opts?.now ?? Date.now()

  const records = await listOfflineRecordsByNamespace('taskDetails', userId, workspaceId)
  const expired: OfflineRecord[] = []
  const alive: OfflineRecord[] = []

  for (const r of records) {
    if (now - r.lastAccessedAt > ttlMs) {
      expired.push(r)
    } else {
      alive.push(r)
    }
  }

  alive.sort((a, b) => b.lastAccessedAt - a.lastAccessedAt)
  const overflow = alive.slice(maxEntries)
  const toDelete = [...expired, ...overflow]

  for (const rec of toDelete) {
    await withSafeFallback(a => a.delete('taskDetails', rec.key), undefined)
  }
  return toDelete.length
}

export async function clearUserOfflineData(userId: string): Promise<void> {
  const adapter = getOfflineDbAdapter()
  for (const store of OFFLINE_STORES) {
    try {
      const records = adapter.listByUser
        ? await adapter.listByUser(store, userId)
        : (await adapter.list(store)).filter(r => r.userId === userId)
      for (const r of records) {
        await adapter.delete(store, r.key)
      }
    } catch {
      // 忽略单 store 异常，尽量清理其他 store
    }
  }
}

export async function clearAllOfflineData(): Promise<void> {
  await withSafeFallback(a => a.clearAll(), undefined)
  await fallbackMemory.clearAll()
}
