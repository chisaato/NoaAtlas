import {
  clearAllOfflineData,
  deleteOfflineRecord,
  listOfflineRecordsByNamespace,
  pruneTaskDetailsLru,
  readOfflineRecord,
  TASK_DETAIL_MAX_ENTRIES,
  TASK_DETAIL_TTL_MS,
  writeOfflineRecord
} from '../utils/offlineDb'
import { clearAtlasPersistenceStorage } from '../utils/pagePersistence'
import { readStorageString } from '../utils/storage'
import { normalizeStarMapGraph, type StarMapGraph, type TaskDetail, type TaskItem } from '../types/atlas'
import type { WorkspaceMetadata } from './useAtlasWorkspace'

export const DEFAULT_REVALIDATE_THROTTLE_MS = 3_000
export const TASK_QUERY_CACHE_MAX_ITEMS = 200
const CACHE_OWNER_KEY = 'noa_atlas_cache_owner_user_id'

// 单查询键最多缓存前 200 条，超出部分走纯在线分页，防止 IndexedDB 膨胀
export function capTaskListForCache(items: TaskItem[], maxItems = TASK_QUERY_CACHE_MAX_ITEMS): TaskItem[] {
  if (items.length <= maxItems) return items
  return items.slice(0, maxItems)
}

interface MemoryEntry<T = unknown> {
  value: T
  updatedAt: number
}

const memoryCache = new Map<string, MemoryEntry>()
const lastRevalidateAt = new Map<string, number>()
const keyAliasMap = new Map<string, string>()

function memKey(userId: string, workspaceId: string, store: string, localKey: string): string {
  return `${userId}:${workspaceId}:${store}:${localKey}`
}

function normalizeTaskLookupKey(idOrKey: string): string {
  return idOrKey.trim().toUpperCase()
}

export function clearAtlasMemoryCache() {
  memoryCache.clear()
  lastRevalidateAt.clear()
  keyAliasMap.clear()
}

export function shouldRevalidateCacheKey(
  key: string,
  throttleMs = DEFAULT_REVALIDATE_THROTTLE_MS,
  now = Date.now()
): boolean {
  const prev = lastRevalidateAt.get(key)
  if (prev !== undefined && now - prev < throttleMs) {
    return false
  }
  lastRevalidateAt.set(key, now)
  return true
}

export function markRevalidated(key: string, now = Date.now()) {
  lastRevalidateAt.set(key, now)
}

export function buildTaskDetailFromEntity(item: TaskItem, workspaceId = ''): TaskDetail {
  const aliases = item.shortKey ? [item.shortKey] : []
  return {
    ...item,
    workspaceId,
    parentTitle: null,
    aliases,
    children: [],
    links: [],
    activities: [],
    activitiesHasMore: false,
    activitiesNextCursor: null
  }
}

export function toTaskEntity(detail: TaskDetail): TaskItem {
  const {
    aliases: _aliases,
    children: _children,
    links: _links,
    activities: _activities,
    activitiesHasMore: _activitiesHasMore,
    activitiesNextCursor: _activitiesNextCursor,
    parentTitle: _parentTitle,
    ...rest
  } = detail
  return {
    ...rest,
    projectName: detail.projectName ?? '',
    stateName: detail.stateName ?? '',
    stateCategory: detail.stateCategory ?? 'Open',
    stateColor: detail.stateColor ?? '#64748b'
  }
}

export function buildTaskQueryCacheKey(params: {
  scopeKind: string
  scopeId: string
  quickFilter: string
  readyOnly: boolean
  appliedJql: string
  searchText: string
  displayMode?: string
  sortField?: string
  sortDir?: string
  page?: number
  limit?: number
}): string {
  const base: Array<string | number | boolean> = [
    params.scopeKind,
    params.scopeId,
    params.quickFilter,
    params.readyOnly,
    params.appliedJql.trim(),
    params.searchText.trim().toLowerCase()
  ]
  if (params.displayMode || params.sortField || params.sortDir) {
    base.push(params.displayMode ?? '', params.sortField ?? '', params.sortDir ?? '')
  }
  if (params.page !== undefined || params.limit !== undefined) {
    base.push(`page=${params.page ?? 1}&limit=${params.limit ?? 20}`)
  }
  return JSON.stringify(base)
}

export function buildStarMapCacheKey(
  scopeKind: string,
  scopeId: string,
  includeClosed = false,
  windowDays?: number
): string {
  const base = `${scopeKind}:${scopeId}:${includeClosed ? 'all' : 'active'}`
  // 仅包含已关闭任务时时间窗口才影响结果，避免无谓分桶
  return includeClosed && windowDays !== undefined ? `${base}:w${windowDays}` : base
}

function readOwnerUserId(): string | null {
  if (typeof window === 'undefined') return null
  try {
    return window.localStorage.getItem(CACHE_OWNER_KEY)
  } catch {
    return null
  }
}

function writeOwnerUserId(userId: string | null) {
  if (typeof window === 'undefined') return
  try {
    if (userId) {
      window.localStorage.setItem(CACHE_OWNER_KEY, userId)
    } else {
      window.localStorage.removeItem(CACHE_OWNER_KEY)
    }
  } catch {
    // 忽略受限存储模式异常
  }
}

export async function purgeAllAtlasOfflineCache(): Promise<void> {
  clearAtlasMemoryCache()
  clearAtlasPersistenceStorage()
  writeOwnerUserId(null)
  await clearAllOfflineData()
}

export async function syncAtlasCacheOwner(userId: string | null | undefined): Promise<void> {
  if (!userId) return
  const prev = readOwnerUserId()
  if (prev && prev !== userId) {
    clearAtlasMemoryCache()
    clearAtlasPersistenceStorage()
    await clearAllOfflineData()
  }
  writeOwnerUserId(userId)
}

export function useAtlasCache() {
  const api = useAtlasApi()

  function resolveNamespace(workspaceIdOverride?: string | null): { userId: string; workspaceId: string } | null {
    const userId = api.authUser.value?.principalId ?? readOwnerUserId()
    const workspaceId = workspaceIdOverride ?? api.activeWorkspaceId.value ?? readStorageString('noa_atlas_workspace_id')
    if (!userId || !workspaceId) return null
    return { userId, workspaceId }
  }

  function registerTaskAliases(userId: string, workspaceId: string, task: { id: string; shortKey?: string | null; displayKey?: string | null; aliases?: string[] }) {
    const canonicalId = task.id
    const keys = [task.id, task.shortKey, task.displayKey, ...(task.aliases ?? [])]
      .filter((k): k is string => Boolean(k && k.trim()))
    for (const k of keys) {
      keyAliasMap.set(memKey(userId, workspaceId, 'alias', normalizeTaskLookupKey(k)), canonicalId)
    }
  }

  function resolveTaskId(userId: string, workspaceId: string, idOrKey: string): string {
    const normalized = normalizeTaskLookupKey(idOrKey)
    return keyAliasMap.get(memKey(userId, workspaceId, 'alias', normalized)) ?? idOrKey
  }

  function getCachedMetaSync(workspaceId?: string | null): WorkspaceMetadata | null {
    const ns = resolveNamespace(workspaceId)
    if (!ns) return null
    return (memoryCache.get(memKey(ns.userId, ns.workspaceId, 'metadata', 'meta'))?.value as WorkspaceMetadata | undefined) ?? null
  }

  async function readCachedMeta(workspaceId?: string | null): Promise<WorkspaceMetadata | null> {
    const ns = resolveNamespace(workspaceId)
    if (!ns) return null
    const sync = getCachedMetaSync(ns.workspaceId)
    if (sync) return sync
    const rec = await readOfflineRecord<WorkspaceMetadata>('metadata', ns.userId, ns.workspaceId, 'meta')
    if (!rec) return null
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'metadata', 'meta'), {
      value: rec.value,
      updatedAt: rec.updatedAt
    })
    return rec.value
  }

  async function writeCachedMeta(meta: WorkspaceMetadata, workspaceId?: string | null): Promise<void> {
    const ns = resolveNamespace(workspaceId)
    if (!ns) return
    const now = Date.now()
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'metadata', 'meta'), {
      value: meta,
      updatedAt: now
    })
    await writeOfflineRecord('metadata', ns.userId, ns.workspaceId, 'meta', meta, now)
  }

  function getCachedTaskListSync(queryKey: string): TaskItem[] | null {
    const ns = resolveNamespace()
    if (!ns) return null
    return (memoryCache.get(memKey(ns.userId, ns.workspaceId, 'taskQueries', queryKey))?.value as TaskItem[] | undefined) ?? null
  }

  async function readCachedTaskList(queryKey: string): Promise<TaskItem[] | null> {
    const ns = resolveNamespace()
    if (!ns) return null
    const sync = getCachedTaskListSync(queryKey)
    if (sync) return sync
    const rec = await readOfflineRecord<TaskItem[]>('taskQueries', ns.userId, ns.workspaceId, queryKey)
    if (!rec) return null
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskQueries', queryKey), {
      value: rec.value,
      updatedAt: rec.updatedAt
    })
    for (const item of rec.value) {
      registerTaskAliases(ns.userId, ns.workspaceId, item)
      memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskEntities', item.id), {
        value: item,
        updatedAt: rec.updatedAt
      })
    }
    return rec.value
  }

  async function upsertTaskEntities(items: TaskItem[], workspaceId?: string | null): Promise<void> {
    const ns = resolveNamespace(workspaceId)
    if (!ns || items.length === 0) return
    const now = Date.now()
    await Promise.all(items.map(async (item) => {
      registerTaskAliases(ns.userId, ns.workspaceId, item)
      memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskEntities', item.id), {
        value: item,
        updatedAt: now
      })
      await writeOfflineRecord('taskEntities', ns.userId, ns.workspaceId, item.id, item, now)
    }))
  }

  async function writeCachedTaskList(queryKey: string, items: TaskItem[]): Promise<void> {
    const ns = resolveNamespace()
    if (!ns) return
    const now = Date.now()
    const capped = capTaskListForCache(items)
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskQueries', queryKey), {
      value: capped,
      updatedAt: now
    })
    await writeOfflineRecord('taskQueries', ns.userId, ns.workspaceId, queryKey, capped, now)
    await upsertTaskEntities(capped, ns.workspaceId)
  }

  function getCachedStarMapSync(scopeKey: string): StarMapGraph | null {
    const ns = resolveNamespace()
    if (!ns) return null
    const cached = memoryCache.get(memKey(ns.userId, ns.workspaceId, 'starMaps', scopeKey))?.value as Partial<StarMapGraph> | undefined
    return cached ? normalizeStarMapGraph(cached) : null
  }

  async function readCachedStarMap(scopeKey: string): Promise<StarMapGraph | null> {
    const ns = resolveNamespace()
    if (!ns) return null
    const sync = getCachedStarMapSync(scopeKey)
    if (sync) return sync
    const rec = await readOfflineRecord<Partial<StarMapGraph>>('starMaps', ns.userId, ns.workspaceId, scopeKey)
    if (!rec) return null
    const normalized = normalizeStarMapGraph(rec.value)
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'starMaps', scopeKey), {
      value: normalized,
      updatedAt: rec.updatedAt
    })
    return normalized
  }

  async function writeCachedStarMap(scopeKey: string, graph: StarMapGraph): Promise<void> {
    const ns = resolveNamespace()
    if (!ns) return
    const now = Date.now()
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'starMaps', scopeKey), {
      value: graph,
      updatedAt: now
    })
    await writeOfflineRecord('starMaps', ns.userId, ns.workspaceId, scopeKey, graph, now)
  }

  function getCachedTaskEntitySync(idOrKey: string): TaskItem | null {
    const ns = resolveNamespace()
    if (!ns) return null
    const resolvedId = resolveTaskId(ns.userId, ns.workspaceId, idOrKey)
    return (memoryCache.get(memKey(ns.userId, ns.workspaceId, 'taskEntities', resolvedId))?.value as TaskItem | undefined) ?? null
  }

  async function readCachedTaskEntity(idOrKey: string): Promise<TaskItem | null> {
    const ns = resolveNamespace()
    if (!ns) return null
    const sync = getCachedTaskEntitySync(idOrKey)
    if (sync) return sync

    const normalized = normalizeTaskLookupKey(idOrKey)
    const direct = await readOfflineRecord<TaskItem>('taskEntities', ns.userId, ns.workspaceId, idOrKey)
    if (direct) {
      registerTaskAliases(ns.userId, ns.workspaceId, direct.value)
      memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskEntities', direct.value.id), {
        value: direct.value,
        updatedAt: direct.updatedAt
      })
      return direct.value
    }

    const all = await listOfflineRecordsByNamespace<TaskItem>('taskEntities', ns.userId, ns.workspaceId)
    const found = all.find(r =>
      r.value.id.toUpperCase() === normalized
      || r.value.shortKey?.toUpperCase() === normalized
      || r.value.displayKey.toUpperCase() === normalized
      || `#${r.value.number}` === normalized
    )
    if (!found) return null
    registerTaskAliases(ns.userId, ns.workspaceId, found.value)
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskEntities', found.value.id), {
      value: found.value,
      updatedAt: found.updatedAt
    })
    return found.value
  }

  function getCachedTaskDetailSync(idOrKey: string): TaskDetail | null {
    const ns = resolveNamespace()
    if (!ns) return null
    const resolvedId = resolveTaskId(ns.userId, ns.workspaceId, idOrKey)
    return (memoryCache.get(memKey(ns.userId, ns.workspaceId, 'taskDetails', resolvedId))?.value as TaskDetail | undefined) ?? null
  }

  async function readCachedTaskDetail(idOrKey: string): Promise<TaskDetail | null> {
    const ns = resolveNamespace()
    if (!ns) return null
    const sync = getCachedTaskDetailSync(idOrKey)
    if (sync) {
      void readOfflineRecord<TaskDetail>('taskDetails', ns.userId, ns.workspaceId, sync.id, true)
      return sync
    }

    const normalized = normalizeTaskLookupKey(idOrKey)
    const resolvedId = resolveTaskId(ns.userId, ns.workspaceId, idOrKey)
    // 先不更新 lastAccessedAt 校验 14 天 TTL，避免把已过期记录提前复活
    const direct = await readOfflineRecord<TaskDetail>('taskDetails', ns.userId, ns.workspaceId, resolvedId, false)
    if (direct) {
      if (Date.now() - direct.lastAccessedAt <= TASK_DETAIL_TTL_MS) {
        registerTaskAliases(ns.userId, ns.workspaceId, direct.value)
        memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskDetails', direct.value.id), {
          value: direct.value,
          updatedAt: direct.updatedAt
        })
        void readOfflineRecord<TaskDetail>('taskDetails', ns.userId, ns.workspaceId, direct.value.id, true)
        return direct.value
      }
      void deleteOfflineRecord('taskDetails', ns.userId, ns.workspaceId, resolvedId)
    }

    const all = await listOfflineRecordsByNamespace<TaskDetail>('taskDetails', ns.userId, ns.workspaceId)
    const now = Date.now()
    const found = all.find(r =>
      now - r.lastAccessedAt <= TASK_DETAIL_TTL_MS && (
        r.value.id.toUpperCase() === normalized
        || r.value.shortKey?.toUpperCase() === normalized
        || r.value.displayKey.toUpperCase() === normalized
        || r.value.aliases.some(a => a.toUpperCase() === normalized)
      )
    )
    if (!found) return null
    registerTaskAliases(ns.userId, ns.workspaceId, found.value)
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskDetails', found.value.id), {
      value: found.value,
      updatedAt: found.updatedAt
    })
    void readOfflineRecord<TaskDetail>('taskDetails', ns.userId, ns.workspaceId, found.value.id, true)
    return found.value
  }

  async function writeCachedTaskDetail(detail: TaskDetail): Promise<void> {
    const ns = resolveNamespace()
    if (!ns) return
    const now = Date.now()
    registerTaskAliases(ns.userId, ns.workspaceId, detail)
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskDetails', detail.id), {
      value: detail,
      updatedAt: now
    })
    await writeOfflineRecord('taskDetails', ns.userId, ns.workspaceId, detail.id, detail, now)
    const entity = toTaskEntity(detail)
    memoryCache.set(memKey(ns.userId, ns.workspaceId, 'taskEntities', detail.id), {
      value: entity,
      updatedAt: now
    })
    await writeOfflineRecord('taskEntities', ns.userId, ns.workspaceId, detail.id, entity, now)
    void pruneTaskDetailsLru(ns.userId, ns.workspaceId, {
      maxEntries: TASK_DETAIL_MAX_ENTRIES,
      ttlMs: TASK_DETAIL_TTL_MS,
      now
    })
  }

  async function removeCachedTask(taskId: string): Promise<void> {
    const ns = resolveNamespace()
    if (!ns) return
    memoryCache.delete(memKey(ns.userId, ns.workspaceId, 'taskDetails', taskId))
    memoryCache.delete(memKey(ns.userId, ns.workspaceId, 'taskEntities', taskId))
    await deleteOfflineRecord('taskDetails', ns.userId, ns.workspaceId, taskId)
    await deleteOfflineRecord('taskEntities', ns.userId, ns.workspaceId, taskId)

    // 同步从内存与 IndexedDB 的所有 taskQueries 列表缓存中剔除该任务（避免临时 local-* 卡片残留）
    const prefix = `${ns.userId}:${ns.workspaceId}:taskQueries:`
    for (const [k, entry] of memoryCache.entries()) {
      if (!k.startsWith(prefix)) continue
      const list = entry.value as TaskItem[]
      const filtered = list.filter(item => item.id !== taskId)
      if (filtered.length !== list.length) {
        entry.value = filtered
        const localKey = k.slice(prefix.length)
        void writeOfflineRecord('taskQueries', ns.userId, ns.workspaceId, localKey, filtered)
      }
    }

    const storedQueries = await listOfflineRecordsByNamespace<TaskItem[]>('taskQueries', ns.userId, ns.workspaceId)
    const keyPrefix = `${ns.userId}:${ns.workspaceId}:`
    for (const rec of storedQueries) {
      const filtered = rec.value.filter(item => item.id !== taskId)
      if (filtered.length !== rec.value.length) {
        const localKey = rec.key.startsWith(keyPrefix) ? rec.key.slice(keyPrefix.length) : rec.key
        await writeOfflineRecord('taskQueries', ns.userId, ns.workspaceId, localKey, filtered)
      }
    }
  }

  async function replaceTaskInCachedLists(updated: TaskItem): Promise<void> {
    const ns = resolveNamespace()
    if (!ns) return
    const prefix = `${ns.userId}:${ns.workspaceId}:taskQueries:`
    for (const [k, entry] of memoryCache.entries()) {
      if (!k.startsWith(prefix)) continue
      const list = entry.value as TaskItem[]
      const idx = list.findIndex(item => item.id === updated.id)
      if (idx >= 0) {
        const next = list.slice()
        next[idx] = { ...next[idx], ...updated }
        entry.value = next
        const localKey = k.slice(prefix.length)
        void writeOfflineRecord('taskQueries', ns.userId, ns.workspaceId, localKey, next)
      }
    }
  }

  function listCachedTaskEntitiesSync(): TaskItem[] {
    const ns = resolveNamespace()
    if (!ns) return []
    const prefix = `${ns.userId}:${ns.workspaceId}:taskEntities:`
    const items: TaskItem[] = []
    for (const [k, entry] of memoryCache.entries()) {
      if (!k.startsWith(prefix)) continue
      const item = entry.value as TaskItem | undefined
      if (item && item.id) items.push(item)
    }
    return items
  }

  async function prependTaskToCachedLists(projectId: string, created: TaskItem): Promise<void> {
    const ns = resolveNamespace()
    if (!ns) return
    const prefix = `${ns.userId}:${ns.workspaceId}:taskQueries:`
    for (const [k, entry] of memoryCache.entries()) {
      if (!k.startsWith(prefix)) continue
      const localKey = k.slice(prefix.length)
      try {
        const parsed = JSON.parse(localKey) as [string, string]
        if (parsed[0] === 'project' && parsed[1] === projectId) {
          const list = entry.value as TaskItem[]
          const next = capTaskListForCache([created, ...list.filter(i => i.id !== created.id)])
          entry.value = next
          void writeOfflineRecord('taskQueries', ns.userId, ns.workspaceId, localKey, next)
        }
      } catch {
        // 忽略非标准查询键
      }
    }
    await upsertTaskEntities([created], ns.workspaceId)
  }

  return {
    resolveNamespace,
    getCachedMetaSync,
    readCachedMeta,
    writeCachedMeta,
    getCachedTaskListSync,
    readCachedTaskList,
    writeCachedTaskList,
    upsertTaskEntities,
    getCachedStarMapSync,
    readCachedStarMap,
    writeCachedStarMap,
    getCachedTaskEntitySync,
    listCachedTaskEntitiesSync,
    readCachedTaskEntity,
    getCachedTaskDetailSync,
    readCachedTaskDetail,
    writeCachedTaskDetail,
    removeCachedTask,
    replaceTaskInCachedLists,
    prependTaskToCachedLists,
    shouldRevalidate: shouldRevalidateCacheKey,
    markRevalidated,
    clearAll: purgeAllAtlasOfflineCache
  }
}
