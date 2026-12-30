import {
  getOfflineDbAdapter,
  OFFLINE_STORES,
  type OfflineKvAdapter,
  type OfflineRecord,
  type OfflineStoreName
} from './offlineDb'
import type { OutboxItem } from './offlineOutbox'
import {
  isComposerDraftNonEmpty,
  PERSIST_PREFIX,
  SESSION_PREFIX,
  type PersistedTaskDetailDraft,
  type TaskDetailDirtyField
} from './pagePersistence'
import type { ComposerDraft } from './taskComposer'

export const READONLY_CACHE_STORES: readonly OfflineStoreName[] = [
  'metadata',
  'taskEntities',
  'taskDetails',
  'taskQueries',
  'starMaps'
]

export const PROTECTED_AUTH_KEY_PATTERNS: readonly RegExp[] = [
  /^noa_atlas_refresh_token$/i,
  /^noa_atlas_refresh_expires_at$/i,
  /token|secret|password|auth/i
]

const PREFERENCE_KEYS = new Set<string>([
  'nuxt-color-mode',
  'noa_atlas_theme_accent',
  'noa-atlas:attachment-preview-mode'
])

const META_KEYS = new Set<string>([
  'noa_atlas_workspace_id',
  'noa_atlas_task_sort',
  'noa_atlas_cache_owner_user_id',
  'noa_atlas_runtime_booted'
])

export type StorageKeyCategory = 'auth' | 'draft' | 'pageState' | 'preference' | 'meta' | 'other'

export interface IndexedDbEntrySummary {
  store: OfflineStoreName
  key: string
  localKey: string
  userId: string
  workspaceId: string
  updatedAt: number
  lastAccessedAt: number
  estimatedBytes: number
  value: unknown
}

export interface IndexedDbStoreSummary {
  store: OfflineStoreName
  currentCount: number
  currentBytes: number
  otherCount: number
  otherBytes: number
  totalCount: number
  totalBytes: number
  latestUpdatedAt: number | null
}

export interface ComposerDraftSummary {
  workspaceId: string
  title: string
  descriptionPreview: string
  projectId: string
  updatedAt: number
  source: 'idb' | 'localStorage' | 'both'
}

export interface TaskDetailDraftSummary {
  taskId: string
  workspaceId: string
  dirtyFields: TaskDetailDirtyField[]
  title?: string
  descriptionMd?: string
  comment?: string
  childTitle?: string
  updatedAt: number
  source: 'idb' | 'localStorage' | 'both'
}

export interface WebStorageEntrySummary {
  area: 'localStorage' | 'sessionStorage'
  key: string
  category: StorageKeyCategory
  masked: boolean
  estimatedBytes: number
  preview: string
  rawValue: string | null
}

export interface CacheStorageBucketSummary {
  name: string
  entryCount: number
  isShell: boolean
  isShareTarget: boolean
  isMeta: boolean
  urls: string[]
}

export interface OtherWorkspaceSummary {
  workspaceId: string
  workspaceName: string
  outboxCount: number
  draftCount: number
  readonlyCacheCount: number
  estimatedBytes: number
}

export interface StorageInventory {
  collectedAt: number
  userId: string | null
  workspaceId: string | null
  quota: {
    usage: number | null
    quota: number | null
    persisted: boolean | null
  }
  stores: Record<OfflineStoreName, IndexedDbStoreSummary>
  entriesByStore: Record<OfflineStoreName, IndexedDbEntrySummary[]>
  currentOutbox: OutboxItem[]
  currentComposerDraft: ComposerDraftSummary | null
  currentTaskDrafts: TaskDetailDraftSummary[]
  otherWorkspaces: OtherWorkspaceSummary[]
  localStorageEntries: WebStorageEntrySummary[]
  sessionStorageEntries: WebStorageEntrySummary[]
  cacheBuckets: CacheStorageBucketSummary[]
  activeShellCacheName: string | null
  shareTargetCount: number
  protectedAuthKeyCount: number
}

export interface StorageInspectorDeps {
  adapter?: OfflineKvAdapter
  localStorage?: Storage | null
  sessionStorage?: Storage | null
  caches?: CacheStorage | null
  navigatorStorage?: StorageManager | null
}

export function isProtectedAuthKey(key: string): boolean {
  const normalized = key.trim()
  if (!normalized) return false
  return PROTECTED_AUTH_KEY_PATTERNS.some(pattern => pattern.test(normalized))
}

export function isNoaStorageKey(key: string): boolean {
  return (
    key.startsWith('noa_atlas_')
    || key.startsWith('noa-atlas')
    || key === 'nuxt-color-mode'
  )
}

export function classifyStorageKey(key: string): StorageKeyCategory {
  if (isProtectedAuthKey(key)) return 'auth'
  if (PREFERENCE_KEYS.has(key) || key.startsWith('noa-atlas-') && key.endsWith('-v1')) {
    return 'preference'
  }
  if (META_KEYS.has(key)) return 'meta'
  if (key.startsWith(PERSIST_PREFIX)) {
    if (key.endsWith(':composerDraft') || key.includes(':taskDraft:')) return 'draft'
    return 'pageState'
  }
  if (key.startsWith(SESSION_PREFIX)) return 'pageState'
  return 'other'
}

export function estimateByteSize(value: unknown): number {
  try {
    const str = typeof value === 'string' ? value : JSON.stringify(value)
    if (!str) return 0
    if (typeof TextEncoder !== 'undefined') {
      return new TextEncoder().encode(str).length
    }
    return str.length * 2
  } catch {
    return 0
  }
}

export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB']
  let idx = 0
  let val = bytes
  while (val >= 1024 && idx < units.length - 1) {
    val /= 1024
    idx += 1
  }
  return idx === 0 ? `${Math.round(val)} B` : `${val.toFixed(val >= 100 ? 0 : 1)} ${units[idx]}`
}

export function parseScopedRecordKey(key: string): { userId: string; workspaceId: string; localKey: string } | null {
  const first = key.indexOf(':')
  if (first <= 0) return null
  const second = key.indexOf(':', first + 1)
  if (second <= first + 1) return null
  return {
    userId: key.slice(0, first),
    workspaceId: key.slice(first + 1, second),
    localKey: key.slice(second + 1)
  }
}

function parsePrefixedWebKey(key: string, prefix: string): { userId: string; workspaceId: string; localKey: string } | null {
  if (!key.startsWith(prefix)) return null
  return parseScopedRecordKey(key.slice(prefix.length))
}

function collectWebStorageEntries(
  storage: Storage | null | undefined,
  area: 'localStorage' | 'sessionStorage'
): { entries: WebStorageEntrySummary[]; protectedCount: number } {
  const entries: WebStorageEntrySummary[] = []
  let protectedCount = 0
  if (!storage) return { entries, protectedCount }

  const keys: string[] = []
  try {
    for (let i = 0; i < storage.length; i += 1) {
      const k = storage.key(i)
      if (k && isNoaStorageKey(k)) keys.push(k)
    }
  } catch {
    return { entries, protectedCount }
  }

  keys.sort()
  for (const key of keys) {
    if (isProtectedAuthKey(key)) {
      protectedCount += 1
      entries.push({
        area,
        key,
        category: 'auth',
        masked: true,
        estimatedBytes: 0,
        preview: '[已屏蔽：认证凭据]',
        rawValue: null
      })
      continue
    }

    let raw: string | null = null
    try {
      raw = storage.getItem(key)
    } catch {
      raw = null
    }
    const bytes = estimateByteSize(raw ?? '')
    entries.push({
      area,
      key,
      category: classifyStorageKey(key),
      masked: false,
      estimatedBytes: bytes,
      preview: raw ? raw.slice(0, 120) : '',
      rawValue: raw
    })
  }

  return { entries, protectedCount }
}

function isNonEmptyTaskDraft(draft: PersistedTaskDetailDraft | null | undefined): draft is PersistedTaskDetailDraft {
  return Boolean(draft && Array.isArray(draft.dirtyFields) && draft.dirtyFields.length > 0)
}

export async function collectStorageInventory(
  opts: {
    userId: string | null
    workspaceId: string | null
    workspaceNames?: Record<string, string>
  },
  deps: StorageInspectorDeps = {}
): Promise<StorageInventory> {
  const adapter = deps.adapter ?? getOfflineDbAdapter()
  const local = deps.localStorage !== undefined
    ? deps.localStorage
    : (typeof window !== 'undefined' ? window.localStorage : null)
  const session = deps.sessionStorage !== undefined
    ? deps.sessionStorage
    : (typeof window !== 'undefined' ? window.sessionStorage : null)
  const cacheApi = deps.caches !== undefined
    ? deps.caches
    : (typeof window !== 'undefined' && 'caches' in window ? window.caches : null)
  const navStorage = deps.navigatorStorage !== undefined
    ? deps.navigatorStorage
    : (typeof navigator !== 'undefined' ? navigator.storage : null)

  let usage: number | null = null
  let quota: number | null = null
  let persisted: boolean | null = null
  if (navStorage) {
    try {
      if (typeof navStorage.estimate === 'function') {
        const est = await navStorage.estimate()
        usage = typeof est.usage === 'number' ? est.usage : null
        quota = typeof est.quota === 'number' ? est.quota : null
      }
      if (typeof navStorage.persisted === 'function') {
        persisted = await navStorage.persisted()
      }
    } catch {
      // 忽略浏览器权限或隐私模式异常
    }
  }

  const stores = {} as Record<OfflineStoreName, IndexedDbStoreSummary>
  const entriesByStore = {} as Record<OfflineStoreName, IndexedDbEntrySummary[]>
  const otherWsMap = new Map<string, OtherWorkspaceSummary>()

  function ensureOtherWs(wsId: string): OtherWorkspaceSummary {
    let existing = otherWsMap.get(wsId)
    if (!existing) {
      existing = {
        workspaceId: wsId,
        workspaceName: opts.workspaceNames?.[wsId] ?? wsId,
        outboxCount: 0,
        draftCount: 0,
        readonlyCacheCount: 0,
        estimatedBytes: 0
      }
      otherWsMap.set(wsId, existing)
    }
    return existing
  }

  const currentOutbox: OutboxItem[] = []
  let currentComposerDraft: ComposerDraftSummary | null = null
  const currentTaskDraftMap = new Map<string, TaskDetailDraftSummary>()

  for (const storeName of OFFLINE_STORES) {
    let records: OfflineRecord[] = []
    try {
      records = await adapter.list(storeName)
    } catch {
      records = []
    }

    const summary: IndexedDbStoreSummary = {
      store: storeName,
      currentCount: 0,
      currentBytes: 0,
      otherCount: 0,
      otherBytes: 0,
      totalCount: 0,
      totalBytes: 0,
      latestUpdatedAt: null
    }
    const entries: IndexedDbEntrySummary[] = []

    for (const rec of records) {
      const parsed = parseScopedRecordKey(rec.key)
      const userId = rec.userId || parsed?.userId || ''
      const workspaceId = rec.workspaceId || parsed?.workspaceId || ''
      const localKey = parsed?.localKey ?? rec.key
      const bytes = estimateByteSize(rec.value)

      entries.push({
        store: storeName,
        key: rec.key,
        localKey,
        userId,
        workspaceId,
        updatedAt: rec.updatedAt,
        lastAccessedAt: rec.lastAccessedAt,
        estimatedBytes: bytes,
        value: rec.value
      })

      summary.totalCount += 1
      summary.totalBytes += bytes
      if (summary.latestUpdatedAt === null || rec.updatedAt > summary.latestUpdatedAt) {
        summary.latestUpdatedAt = rec.updatedAt
      }

      const belongsToCurrentUser = !opts.userId || userId === opts.userId
      const isCurrentWs = Boolean(opts.workspaceId && belongsToCurrentUser && workspaceId === opts.workspaceId)

      if (isCurrentWs) {
        summary.currentCount += 1
        summary.currentBytes += bytes

        if (storeName === 'outbox') {
          currentOutbox.push(rec.value as OutboxItem)
        } else if (storeName === 'drafts') {
          if (localKey === 'composerDraft') {
            const draft = rec.value as ComposerDraft
            if (isComposerDraftNonEmpty(draft)) {
              currentComposerDraft = {
                workspaceId,
                title: draft.title ?? '',
                descriptionPreview: (draft.descriptionMd ?? '').slice(0, 120),
                projectId: draft.projectId ?? '',
                updatedAt: rec.updatedAt,
                source: 'idb'
              }
            }
          } else if (localKey.startsWith('taskDraft:')) {
            const taskId = localKey.slice('taskDraft:'.length)
            const draft = rec.value as PersistedTaskDetailDraft
            if (isNonEmptyTaskDraft(draft)) {
              currentTaskDraftMap.set(taskId, {
                taskId,
                workspaceId,
                dirtyFields: [...draft.dirtyFields],
                title: draft.title,
                descriptionMd: draft.descriptionMd,
                comment: draft.comment,
                childTitle: draft.childTitle,
                updatedAt: draft.updatedAt || rec.updatedAt,
                source: 'idb'
              })
            }
          }
        }
      } else if (belongsToCurrentUser && workspaceId) {
        summary.otherCount += 1
        summary.otherBytes += bytes
        const other = ensureOtherWs(workspaceId)
        other.estimatedBytes += bytes
        if (storeName === 'outbox') {
          other.outboxCount += 1
        } else if (storeName === 'drafts') {
          if (localKey === 'composerDraft' && isComposerDraftNonEmpty(rec.value as ComposerDraft)) {
            other.draftCount += 1
          } else if (localKey.startsWith('taskDraft:') && isNonEmptyTaskDraft(rec.value as PersistedTaskDetailDraft)) {
            other.draftCount += 1
          }
        } else if (READONLY_CACHE_STORES.includes(storeName)) {
          other.readonlyCacheCount += 1
        }
      } else {
        summary.otherCount += 1
        summary.otherBytes += bytes
      }
    }

    entries.sort((a, b) => b.updatedAt - a.updatedAt)
    stores[storeName] = summary
    entriesByStore[storeName] = entries
  }

  // 从 localStorage 补全可能尚未异步落入 IndexedDB 的草稿
  const localResult = collectWebStorageEntries(local, 'localStorage')
  const sessionResult = collectWebStorageEntries(session, 'sessionStorage')

  for (const entry of localResult.entries) {
    const parsed = parsePrefixedWebKey(entry.key, PERSIST_PREFIX)
    if (!parsed || !entry.rawValue) continue
    const belongsToCurrentUser = !opts.userId || parsed.userId === opts.userId
    if (!belongsToCurrentUser) continue

    if (parsed.localKey === 'composerDraft') {
      try {
        const draft = JSON.parse(entry.rawValue) as ComposerDraft
        if (!isComposerDraftNonEmpty(draft)) continue
        if (opts.workspaceId && parsed.workspaceId === opts.workspaceId) {
          if (currentComposerDraft) {
            currentComposerDraft.source = 'both'
          } else {
            currentComposerDraft = {
              workspaceId: parsed.workspaceId,
              title: draft.title ?? '',
              descriptionPreview: (draft.descriptionMd ?? '').slice(0, 120),
              projectId: draft.projectId ?? '',
              updatedAt: Date.now(),
              source: 'localStorage'
            }
          }
        } else if (parsed.workspaceId && !otherWsMap.get(parsed.workspaceId)?.draftCount) {
          ensureOtherWs(parsed.workspaceId).draftCount += 1
        }
      } catch {
        // 忽略损坏 JSON
      }
    } else if (parsed.localKey.startsWith('taskDraft:')) {
      const taskId = parsed.localKey.slice('taskDraft:'.length)
      try {
        const draft = JSON.parse(entry.rawValue) as PersistedTaskDetailDraft
        if (!isNonEmptyTaskDraft(draft)) continue
        if (opts.workspaceId && parsed.workspaceId === opts.workspaceId) {
          const existing = currentTaskDraftMap.get(taskId)
          if (existing) {
            existing.source = 'both'
          } else {
            currentTaskDraftMap.set(taskId, {
              taskId,
              workspaceId: parsed.workspaceId,
              dirtyFields: [...draft.dirtyFields],
              title: draft.title,
              descriptionMd: draft.descriptionMd,
              comment: draft.comment,
              childTitle: draft.childTitle,
              updatedAt: draft.updatedAt || Date.now(),
              source: 'localStorage'
            })
          }
        } else if (parsed.workspaceId) {
          const alreadyInIdb = entriesByStore.drafts.some(
            e => e.workspaceId === parsed.workspaceId && e.localKey === parsed.localKey
          )
          if (!alreadyInIdb) {
            ensureOtherWs(parsed.workspaceId).draftCount += 1
          }
        }
      } catch {
        // 忽略损坏 JSON
      }
    }
  }

  const cacheBuckets: CacheStorageBucketSummary[] = []
  let activeShellCacheName: string | null = null
  let shareTargetCount = 0

  if (cacheApi) {
    try {
      const names = await cacheApi.keys()
      for (const name of names.sort()) {
        if (!name.startsWith('noa-atlas-')) continue
        const cache = await cacheApi.open(name)
        const reqs = await cache.keys()
        const urls = reqs.map(r => {
          try {
            return new URL(r.url).pathname
          } catch {
            return r.url
          }
        })
        const isShell = name.startsWith('noa-atlas-shell-')
        const isShareTarget = name === 'noa-atlas-share-target-v1'
        const isMeta = name === 'noa-atlas-sw-meta'
        if (isShell) activeShellCacheName = name
        if (isShareTarget) shareTargetCount = urls.length
        if (isMeta) {
          try {
            const metaRes = await cache.match('/__atlas_active_cache__')
            if (metaRes) {
              const txt = (await metaRes.text()).trim()
              if (txt) activeShellCacheName = txt
            }
          } catch {
            // 忽略读取失败
          }
        }
        cacheBuckets.push({
          name,
          entryCount: urls.length,
          isShell,
          isShareTarget,
          isMeta,
          urls
        })
      }
    } catch {
      // 忽略 CacheStorage 访问异常
    }
  }

  currentOutbox.sort((a, b) => a.createdAt - b.createdAt)
  const currentTaskDrafts = Array.from(currentTaskDraftMap.values()).sort((a, b) => b.updatedAt - a.updatedAt)
  const otherWorkspaces = Array.from(otherWsMap.values())
    .filter(w => w.outboxCount > 0 || w.draftCount > 0 || w.readonlyCacheCount > 0)
    .sort((a, b) => (b.outboxCount + b.draftCount) - (a.outboxCount + a.draftCount))

  return {
    collectedAt: Date.now(),
    userId: opts.userId,
    workspaceId: opts.workspaceId,
    quota: { usage, quota, persisted },
    stores,
    entriesByStore,
    currentOutbox,
    currentComposerDraft,
    currentTaskDrafts,
    otherWorkspaces,
    localStorageEntries: localResult.entries,
    sessionStorageEntries: sessionResult.entries,
    cacheBuckets,
    activeShellCacheName,
    shareTargetCount,
    protectedAuthKeyCount: localResult.protectedCount + sessionResult.protectedCount
  }
}
