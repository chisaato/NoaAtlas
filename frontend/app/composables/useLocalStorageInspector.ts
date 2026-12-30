import {
  collectStorageInventory,
  isNoaStorageKey,
  isProtectedAuthKey,
  parseScopedRecordKey,
  READONLY_CACHE_STORES,
  type StorageInspectorDeps,
  type StorageInventory
} from '~/utils/localStorageInspector'
import { getOfflineDbAdapter, type OfflineStoreName } from '~/utils/offlineDb'
import {
  clearComposerDraftStorage,
  clearTaskDetailDraft,
  PERSIST_PREFIX,
  SESSION_PREFIX
} from '~/utils/pagePersistence'
import { SHARE_TARGET_CACHE_NAME } from '~/utils/shareTarget'
import { clearAtlasMemoryCache } from './useAtlasCache'

const PAGE_STATE_LOCAL_KEYS = new Set(['viewState', 'indexSession', 'lastRoute'])

function isPageStateStorageKey(key: string): boolean {
  if (key.startsWith(SESSION_PREFIX)) return true
  if (!key.startsWith(PERSIST_PREFIX)) return false
  const parsed = parseScopedRecordKey(key.slice(PERSIST_PREFIX.length))
  if (!parsed) return false
  return PAGE_STATE_LOCAL_KEYS.has(parsed.localKey)
}

function removeMatchingWebKeys(
  storage: Storage | null | undefined,
  predicate: (key: string) => boolean
) {
  if (!storage) return
  const targets: string[] = []
  try {
    for (let i = 0; i < storage.length; i += 1) {
      const k = storage.key(i)
      if (!k || isProtectedAuthKey(k)) continue
      if (predicate(k)) targets.push(k)
    }
    for (const k of targets) {
      storage.removeItem(k)
    }
  } catch {
    // 忽略受限存储异常
  }
}

export function useLocalStorageInspector() {
  const api = useAtlasApi()
  const cache = useAtlasCache()
  const ws = useAtlasWorkspace()
  const sync = useOfflineSync()
  const composer = useTaskComposer()

  const inventory = useState<StorageInventory | null>('atlas-storage-inventory', () => null)
  const loading = useState<boolean>('atlas-storage-inventory-loading', () => false)
  const error = useState<string | null>('atlas-storage-inventory-error', () => null)

  function buildWorkspaceNameMap(): Record<string, string> {
    const map: Record<string, string> = {}
    for (const item of ws.meta.value.workspaces) {
      map[item.id] = item.name
    }
    return map
  }

  async function refreshInventory(deps?: StorageInspectorDeps): Promise<StorageInventory> {
    loading.value = true
    error.value = null
    try {
      const ns = cache.resolveNamespace()
      const result = await collectStorageInventory(
        {
          userId: ns?.userId ?? api.authUser.value?.principalId ?? null,
          workspaceId: ns?.workspaceId ?? api.activeWorkspaceId.value ?? null,
          workspaceNames: buildWorkspaceNameMap()
        },
        deps
      )
      inventory.value = result
      return result
    } catch (err) {
      error.value = err instanceof Error ? err.message : '读取本地存储失败'
      throw err
    } finally {
      loading.value = false
    }
  }

  async function requestStoragePersistence(): Promise<boolean | null> {
    if (typeof navigator === 'undefined' || !navigator.storage?.persist) return null
    try {
      const granted = await navigator.storage.persist()
      await refreshInventory()
      return granted
    } catch {
      return null
    }
  }

  async function clearSingleStore(
    store: OfflineStoreName,
    scope: 'current' | 'all' = 'current'
  ): Promise<number> {
    const adapter = getOfflineDbAdapter()
    const ns = cache.resolveNamespace()
    const records = await adapter.list(store)
    let removed = 0

    for (const rec of records) {
      if (scope === 'current') {
        if (!ns || rec.userId !== ns.userId || rec.workspaceId !== ns.workspaceId) continue
      }
      await adapter.delete(store, rec.key)
      removed += 1
    }

    if (READONLY_CACHE_STORES.includes(store)) {
      clearAtlasMemoryCache()
    }
    if (store === 'outbox') {
      await sync.hydrateOutbox(true)
    }
    if (store === 'drafts') {
      if (scope === 'current' && ns) {
        clearComposerDraftStorage(ns.userId, ns.workspaceId)
      }
      composer.clearDraft()
    }

    await refreshInventory()
    return removed
  }

  async function clearReadonlyCache(opts: {
    scope?: 'current' | 'all'
    includePageStates?: boolean
  } = {}): Promise<number> {
    const scope = opts.scope ?? 'current'
    const adapter = getOfflineDbAdapter()
    const ns = cache.resolveNamespace()
    const targetStores: OfflineStoreName[] = opts.includePageStates
      ? [...READONLY_CACHE_STORES, 'pageStates']
      : [...READONLY_CACHE_STORES]

    let removed = 0
    for (const store of targetStores) {
      const records = await adapter.list(store)
      for (const rec of records) {
        if (scope === 'current') {
          if (!ns || rec.userId !== ns.userId || rec.workspaceId !== ns.workspaceId) continue
        }
        await adapter.delete(store, rec.key)
        removed += 1
      }
    }

    if (opts.includePageStates && typeof window !== 'undefined') {
      const matchScope = (key: string) => {
        if (!isPageStateStorageKey(key)) return false
        if (scope === 'all') return true
        if (!ns) return false
        const body = key.startsWith(PERSIST_PREFIX)
          ? key.slice(PERSIST_PREFIX.length)
          : key.slice(SESSION_PREFIX.length)
        const parsed = parseScopedRecordKey(body)
        return Boolean(parsed && parsed.userId === ns.userId && parsed.workspaceId === ns.workspaceId)
      }
      removeMatchingWebKeys(window.localStorage, matchScope)
      removeMatchingWebKeys(window.sessionStorage, matchScope)
    }

    clearAtlasMemoryCache()

    if (typeof navigator === 'undefined' || navigator.onLine) {
      try {
        await ws.refreshMetadata({ force: true })
      } catch {
        // 离线或弱网时不阻断清理流程
      }
    }

    await refreshInventory()
    return removed
  }

  async function removeCachedTaskDetail(taskId: string): Promise<void> {
    const adapter = getOfflineDbAdapter()
    const ns = cache.resolveNamespace()
    if (!ns) return
    await adapter.delete('taskDetails', `${ns.userId}:${ns.workspaceId}:${taskId}`)
    clearAtlasMemoryCache()
    await refreshInventory()
  }

  async function discardComposerDraftLocal(): Promise<void> {
    composer.clearDraft()
    await refreshInventory()
  }

  async function discardTaskDetailDraftLocal(taskId: string): Promise<void> {
    const ns = cache.resolveNamespace()
    if (!ns) return
    clearTaskDetailDraft(ns.userId, ns.workspaceId, taskId)
    await refreshInventory()
  }

  async function clearShareTargetCache(): Promise<void> {
    if (typeof window !== 'undefined' && 'caches' in window) {
      await window.caches.delete(SHARE_TARGET_CACHE_NAME)
    }
    await refreshInventory()
  }

  async function clearPwaShellCacheAndReload(): Promise<void> {
    if (typeof window !== 'undefined' && 'caches' in window) {
      const names = await window.caches.keys()
      await Promise.all(
        names
          .filter(name => name.startsWith('noa-atlas-shell-') || name === 'noa-atlas-sw-meta')
          .map(name => window.caches.delete(name))
      )
      window.location.reload()
    }
  }

  async function deleteIndexedDbEntry(store: OfflineStoreName, key: string): Promise<void> {
    const adapter = getOfflineDbAdapter()
    await adapter.delete(store, key)
    if (READONLY_CACHE_STORES.includes(store)) {
      clearAtlasMemoryCache()
    }
    if (store === 'outbox') {
      await sync.hydrateOutbox(true)
    }
    await refreshInventory()
  }

  async function deleteWebStorageKey(
    area: 'localStorage' | 'sessionStorage',
    key: string
  ): Promise<boolean> {
    if (isProtectedAuthKey(key)) return false
    if (typeof window === 'undefined') return false
    const storage = area === 'localStorage' ? window.localStorage : window.sessionStorage
    storage.removeItem(key)
    await refreshInventory()
    return true
  }

  async function wipeAllLocalDataPreservingAuth(): Promise<void> {
    const adapter = getOfflineDbAdapter()
    await adapter.clearAll()
    clearAtlasMemoryCache()

    if (typeof window !== 'undefined') {
      const shouldDelete = (key: string) => isNoaStorageKey(key) && !isProtectedAuthKey(key)
      removeMatchingWebKeys(window.localStorage, shouldDelete)
      removeMatchingWebKeys(window.sessionStorage, shouldDelete)

      if ('caches' in window) {
        const names = await window.caches.keys()
        await Promise.all(
          names
            .filter(name => name.startsWith('noa-atlas-'))
            .map(name => window.caches.delete(name))
        )
      }
    }

    await sync.hydrateOutbox(true)
    composer.clearDraft()
    await refreshInventory()
  }

  return {
    inventory: readonly(inventory),
    loading: readonly(loading),
    error: readonly(error),
    refreshInventory,
    requestStoragePersistence,
    clearSingleStore,
    clearReadonlyCache,
    removeCachedTaskDetail,
    discardComposerDraftLocal,
    discardTaskDetailDraftLocal,
    clearShareTargetCache,
    clearPwaShellCacheAndReload,
    deleteIndexedDbEntry,
    deleteWebStorageKey,
    wipeAllLocalDataPreservingAuth
  }
}
