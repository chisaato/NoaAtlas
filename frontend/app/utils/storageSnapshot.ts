import {
  classifyStorageKey,
  isNoaStorageKey,
  isProtectedAuthKey,
  parseScopedRecordKey,
  READONLY_CACHE_STORES,
  type StorageInspectorDeps
} from './localStorageInspector'
import {
  buildScopedKey,
  getOfflineDbAdapter,
  OFFLINE_STORES,
  type OfflineRecord,
  type OfflineStoreName
} from './offlineDb'
import { PERSIST_PREFIX, SESSION_PREFIX } from './pagePersistence'

export const SNAPSHOT_SCHEMA_VERSION = 1 as const

export type SnapshotScope = 'current_workspace' | 'all_workspaces'
export type SnapshotSection = 'outbox' | 'drafts' | 'pageStates' | 'readonlyCache'
export type SnapshotImportMode = 'merge_skip' | 'merge_overwrite'

export interface SnapshotNamespace {
  userId: string | null
  workspaceId: string | null
}

export interface SnapshotWebEntry {
  area: 'localStorage' | 'sessionStorage'
  key: string
  value: string
}

export interface AtlasStorageSnapshotV1 {
  schemaVersion: typeof SNAPSHOT_SCHEMA_VERSION
  exportedAt: string
  scope: SnapshotScope
  includedSections: SnapshotSection[]
  source: SnapshotNamespace
  indexedDb: Partial<Record<OfflineStoreName, OfflineRecord[]>>
  webStorage: SnapshotWebEntry[]
}

export interface BuildStorageSnapshotOptions {
  userId: string | null
  workspaceId: string | null
  scope?: SnapshotScope
  includedSections?: SnapshotSection[]
}

export interface SnapshotCategoryCounts {
  outbox: number
  drafts: number
  pageStates: number
  readonlyCache: number
  webStorage: number
  total: number
}

export interface SnapshotInspectResult {
  ok: boolean
  error?: string
  snapshot?: AtlasStorageSnapshotV1
  strippedProtectedKeysCount: number
  namespaceMismatch: boolean
  userMismatch: boolean
  workspaceMismatch: boolean
  counts: SnapshotCategoryCounts
}

export interface ApplySnapshotImportOptions {
  currentNamespace: SnapshotNamespace
  mode?: SnapshotImportMode
  remapToCurrentNamespace?: boolean
  includeReadonlyCache?: boolean
}

export interface SnapshotImportResult {
  importedCount: number
  skippedCount: number
  strippedProtectedKeysCount: number
  remappedCount: number
}

const DEFAULT_EXPORT_SECTIONS: SnapshotSection[] = ['outbox', 'drafts', 'pageStates']

function resolveStoresForSections(sections: SnapshotSection[]): OfflineStoreName[] {
  const set = new Set<OfflineStoreName>()
  if (sections.includes('outbox')) set.add('outbox')
  if (sections.includes('drafts')) set.add('drafts')
  if (sections.includes('pageStates')) set.add('pageStates')
  if (sections.includes('readonlyCache')) {
    for (const store of READONLY_CACHE_STORES) {
      set.add(store)
    }
  }
  return Array.from(set)
}

function getWebStorageSafe(
  area: 'localStorage' | 'sessionStorage',
  deps?: StorageInspectorDeps
): Storage | null {
  if (area === 'localStorage') {
    if (deps?.localStorage !== undefined) return deps.localStorage
    return typeof window !== 'undefined' ? window.localStorage : null
  }
  if (deps?.sessionStorage !== undefined) return deps.sessionStorage
  return typeof window !== 'undefined' ? window.sessionStorage : null
}

function matchesWebKeySections(key: string, sections: SnapshotSection[]): boolean {
  const category = classifyStorageKey(key)
  if (category === 'auth') return false
  if (category === 'draft') return sections.includes('drafts')
  if (category === 'pageState') return sections.includes('pageStates')
  // 偏好与非认证元信息仅在包含界面状态时一并导出
  if (category === 'preference' || category === 'meta') {
    return sections.includes('pageStates')
  }
  return false
}

function matchesWebKeyScope(
  key: string,
  scope: SnapshotScope,
  userId: string | null,
  workspaceId: string | null
): boolean {
  const body = key.startsWith(PERSIST_PREFIX)
    ? key.slice(PERSIST_PREFIX.length)
    : key.startsWith(SESSION_PREFIX)
      ? key.slice(SESSION_PREFIX.length)
      : null

  if (!body) {
    return scope === 'all_workspaces'
  }

  const parsed = parseScopedRecordKey(body)
  if (!parsed) {
    return scope === 'all_workspaces'
  }

  if (userId && parsed.userId !== userId) return false
  if (scope === 'current_workspace') {
    return Boolean(workspaceId && parsed.workspaceId === workspaceId)
  }
  return true
}

function collectExportWebStorageEntries(
  storage: Storage | null,
  area: 'localStorage' | 'sessionStorage',
  opts: {
    scope: SnapshotScope
    sections: SnapshotSection[]
    userId: string | null
    workspaceId: string | null
  }
): SnapshotWebEntry[] {
  if (!storage) return []
  const result: SnapshotWebEntry[] = []
  const keys: string[] = []
  try {
    for (let i = 0; i < storage.length; i += 1) {
      const k = storage.key(i)
      if (k) keys.push(k)
    }
  } catch {
    return []
  }

  keys.sort()
  for (const key of keys) {
    if (!isNoaStorageKey(key) || isProtectedAuthKey(key)) continue
    if (!matchesWebKeySections(key, opts.sections)) continue
    if (!matchesWebKeyScope(key, opts.scope, opts.userId, opts.workspaceId)) continue

    let value: string | null = null
    try {
      value = storage.getItem(key)
    } catch {
      value = null
    }
    if (value === null) continue
    result.push({ area, key, value })
  }

  return result
}

export async function buildStorageSnapshot(
  opts: BuildStorageSnapshotOptions,
  deps: StorageInspectorDeps = {}
): Promise<AtlasStorageSnapshotV1> {
  const scope: SnapshotScope = opts.scope ?? 'current_workspace'
  const includedSections: SnapshotSection[] = opts.includedSections?.length
    ? Array.from(new Set(opts.includedSections))
    : [...DEFAULT_EXPORT_SECTIONS]

  const adapter = deps.adapter ?? getOfflineDbAdapter()
  const targetStores = resolveStoresForSections(includedSections)
  const indexedDb: Partial<Record<OfflineStoreName, OfflineRecord[]>> = {}

  for (const store of targetStores) {
    let records: OfflineRecord[] = []
    try {
      records = await adapter.list(store)
    } catch {
      records = []
    }

    const filtered = records.filter((rec) => {
      if (!rec || typeof rec.key !== 'string') return false
      if (isProtectedAuthKey(rec.key)) return false

      const parsed = parseScopedRecordKey(rec.key)
      const recUserId = rec.userId || parsed?.userId || ''
      const recWorkspaceId = rec.workspaceId || parsed?.workspaceId || ''

      if (opts.userId && recUserId !== opts.userId) return false
      if (scope === 'current_workspace') {
        return Boolean(opts.workspaceId && recWorkspaceId === opts.workspaceId)
      }
      return true
    })

    if (filtered.length > 0) {
      indexedDb[store] = filtered
    }
  }

  const localStorage = getWebStorageSafe('localStorage', deps)
  const sessionStorage = getWebStorageSafe('sessionStorage', deps)
  const webStorage = [
    ...collectExportWebStorageEntries(localStorage, 'localStorage', {
      scope,
      sections: includedSections,
      userId: opts.userId,
      workspaceId: opts.workspaceId
    }),
    ...collectExportWebStorageEntries(sessionStorage, 'sessionStorage', {
      scope,
      sections: includedSections,
      userId: opts.userId,
      workspaceId: opts.workspaceId
    })
  ]

  return {
    schemaVersion: SNAPSHOT_SCHEMA_VERSION,
    exportedAt: new Date().toISOString(),
    scope,
    includedSections,
    source: {
      userId: opts.userId,
      workspaceId: opts.workspaceId
    },
    indexedDb,
    webStorage
  }
}

function emptyCounts(): SnapshotCategoryCounts {
  return {
    outbox: 0,
    drafts: 0,
    pageStates: 0,
    readonlyCache: 0,
    webStorage: 0,
    total: 0
  }
}

export function inspectStorageSnapshot(
  rawJson: string,
  currentNamespace: SnapshotNamespace
): SnapshotInspectResult {
  let raw: unknown
  try {
    raw = JSON.parse(rawJson)
  } catch (err) {
    return {
      ok: false,
      error: `无效的 JSON 格式：${err instanceof Error ? err.message : '解析失败'}`,
      strippedProtectedKeysCount: 0,
      namespaceMismatch: false,
      userMismatch: false,
      workspaceMismatch: false,
      counts: emptyCounts()
    }
  }

  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
    return {
      ok: false,
      error: '快照根节点必须是 JSON 对象',
      strippedProtectedKeysCount: 0,
      namespaceMismatch: false,
      userMismatch: false,
      workspaceMismatch: false,
      counts: emptyCounts()
    }
  }

  const obj = raw as Record<string, unknown>
  if (obj.schemaVersion !== SNAPSHOT_SCHEMA_VERSION) {
    return {
      ok: false,
      error: `不支持的快照版本：${String(obj.schemaVersion ?? '未知')}（仅支持 schemaVersion: ${SNAPSHOT_SCHEMA_VERSION}）`,
      strippedProtectedKeysCount: 0,
      namespaceMismatch: false,
      userMismatch: false,
      workspaceMismatch: false,
      counts: emptyCounts()
    }
  }

  if (obj.indexedDb !== undefined && (typeof obj.indexedDb !== 'object' || obj.indexedDb === null || Array.isArray(obj.indexedDb))) {
    return {
      ok: false,
      error: '快照结构无效：indexedDb 字段必须是对象',
      strippedProtectedKeysCount: 0,
      namespaceMismatch: false,
      userMismatch: false,
      workspaceMismatch: false,
      counts: emptyCounts()
    }
  }

  if (obj.webStorage !== undefined && !Array.isArray(obj.webStorage)) {
    return {
      ok: false,
      error: '快照结构无效：webStorage 字段必须是数组',
      strippedProtectedKeysCount: 0,
      namespaceMismatch: false,
      userMismatch: false,
      workspaceMismatch: false,
      counts: emptyCounts()
    }
  }

  let strippedProtectedKeysCount = 0
  const sanitizedIndexedDb: Partial<Record<OfflineStoreName, OfflineRecord[]>> = {}
  const rawIndexedDb = (obj.indexedDb ?? {}) as Record<string, unknown>

  for (const store of OFFLINE_STORES) {
    const rawList = rawIndexedDb[store]
    if (!Array.isArray(rawList)) continue
    const cleanList: OfflineRecord[] = []
    for (const item of rawList) {
      if (!item || typeof item !== 'object') continue
      const rec = item as Partial<OfflineRecord>
      if (typeof rec.key !== 'string' || !rec.key.trim()) continue
      if (isProtectedAuthKey(rec.key)) {
        strippedProtectedKeysCount += 1
        continue
      }
      cleanList.push({
        key: rec.key,
        userId: typeof rec.userId === 'string' ? rec.userId : '',
        workspaceId: typeof rec.workspaceId === 'string' ? rec.workspaceId : '',
        value: rec.value,
        updatedAt: typeof rec.updatedAt === 'number' ? rec.updatedAt : Date.now(),
        lastAccessedAt: typeof rec.lastAccessedAt === 'number' ? rec.lastAccessedAt : Date.now()
      })
    }
    if (cleanList.length > 0) {
      sanitizedIndexedDb[store] = cleanList
    }
  }

  const sanitizedWebStorage: SnapshotWebEntry[] = []
  const rawWebList = Array.isArray(obj.webStorage) ? obj.webStorage : []
  for (const item of rawWebList) {
    if (!item || typeof item !== 'object') continue
    const entry = item as Partial<SnapshotWebEntry>
    if (typeof entry.key !== 'string' || !entry.key.trim()) continue
    if (isProtectedAuthKey(entry.key)) {
      strippedProtectedKeysCount += 1
      continue
    }
    if (entry.area !== 'localStorage' && entry.area !== 'sessionStorage') continue
    if (typeof entry.value !== 'string') continue
    sanitizedWebStorage.push({
      area: entry.area,
      key: entry.key,
      value: entry.value
    })
  }

  const rawSource = (obj.source && typeof obj.source === 'object' ? obj.source : {}) as Record<string, unknown>
  const source: SnapshotNamespace = {
    userId: typeof rawSource.userId === 'string' ? rawSource.userId : null,
    workspaceId: typeof rawSource.workspaceId === 'string' ? rawSource.workspaceId : null
  }

  const userMismatch = Boolean(
    source.userId && currentNamespace.userId && source.userId !== currentNamespace.userId
  )
  const workspaceMismatch = Boolean(
    source.workspaceId && currentNamespace.workspaceId && source.workspaceId !== currentNamespace.workspaceId
  )

  const readonlyCount = READONLY_CACHE_STORES.reduce(
    (sum, store) => sum + (sanitizedIndexedDb[store]?.length ?? 0),
    0
  )
  const counts: SnapshotCategoryCounts = {
    outbox: sanitizedIndexedDb.outbox?.length ?? 0,
    drafts: sanitizedIndexedDb.drafts?.length ?? 0,
    pageStates: sanitizedIndexedDb.pageStates?.length ?? 0,
    readonlyCache: readonlyCount,
    webStorage: sanitizedWebStorage.length,
    total: 0
  }
  counts.total = counts.outbox + counts.drafts + counts.pageStates + counts.readonlyCache + counts.webStorage

  const scope: SnapshotScope = obj.scope === 'all_workspaces' ? 'all_workspaces' : 'current_workspace'
  const includedSections = Array.isArray(obj.includedSections)
    ? obj.includedSections.filter((s): s is SnapshotSection =>
        s === 'outbox' || s === 'drafts' || s === 'pageStates' || s === 'readonlyCache'
      )
    : [...DEFAULT_EXPORT_SECTIONS]

  const snapshot: AtlasStorageSnapshotV1 = {
    schemaVersion: SNAPSHOT_SCHEMA_VERSION,
    exportedAt: typeof obj.exportedAt === 'string' ? obj.exportedAt : new Date().toISOString(),
    scope,
    includedSections,
    source,
    indexedDb: sanitizedIndexedDb,
    webStorage: sanitizedWebStorage
  }

  return {
    ok: true,
    snapshot,
    strippedProtectedKeysCount,
    namespaceMismatch: userMismatch || workspaceMismatch,
    userMismatch,
    workspaceMismatch,
    counts
  }
}

function remapWebKeyIfNeeded(
  key: string,
  targetNs: SnapshotNamespace
): { key: string; remapped: boolean } {
  if (!targetNs.userId || !targetNs.workspaceId) {
    return { key, remapped: false }
  }
  const prefix = key.startsWith(PERSIST_PREFIX)
    ? PERSIST_PREFIX
    : key.startsWith(SESSION_PREFIX)
      ? SESSION_PREFIX
      : null
  if (!prefix) {
    return { key, remapped: false }
  }
  const parsed = parseScopedRecordKey(key.slice(prefix.length))
  if (!parsed) {
    return { key, remapped: false }
  }
  const nextKey = `${prefix}${buildScopedKey(targetNs.userId, targetNs.workspaceId, parsed.localKey)}`
  return { key: nextKey, remapped: nextKey !== key }
}

export async function applyStorageSnapshotImport(
  parsed: AtlasStorageSnapshotV1,
  opts: ApplySnapshotImportOptions,
  deps: StorageInspectorDeps = {}
): Promise<SnapshotImportResult> {
  const mode: SnapshotImportMode = opts.mode ?? 'merge_skip'
  const remap = Boolean(opts.remapToCurrentNamespace)
  const includeReadonly = Boolean(opts.includeReadonlyCache)
  const adapter = deps.adapter ?? getOfflineDbAdapter()

  const targetStores: OfflineStoreName[] = includeReadonly
    ? ['outbox', 'drafts', 'pageStates', ...READONLY_CACHE_STORES]
    : ['outbox', 'drafts', 'pageStates']

  let importedCount = 0
  let skippedCount = 0
  let strippedProtectedKeysCount = 0
  let remappedCount = 0

  for (const store of targetStores) {
    const list = parsed.indexedDb[store]
    if (!Array.isArray(list)) continue

    for (const rec of list) {
      if (!rec || typeof rec.key !== 'string' || !rec.key.trim()) continue
      if (isProtectedAuthKey(rec.key)) {
        strippedProtectedKeysCount += 1
        continue
      }

      let targetKey = rec.key
      let targetUserId = rec.userId
      let targetWorkspaceId = rec.workspaceId

      if (remap && opts.currentNamespace.userId && opts.currentNamespace.workspaceId) {
        const scoped = parseScopedRecordKey(rec.key)
        const localKey = scoped?.localKey ?? rec.key
        targetUserId = opts.currentNamespace.userId
        targetWorkspaceId = opts.currentNamespace.workspaceId
        targetKey = buildScopedKey(targetUserId, targetWorkspaceId, localKey)
        if (targetKey !== rec.key || rec.userId !== targetUserId || rec.workspaceId !== targetWorkspaceId) {
          remappedCount += 1
        }
      }

      const existing = await adapter.get(store, targetKey)
      if (existing && mode === 'merge_skip') {
        skippedCount += 1
        continue
      }

      await adapter.put(store, {
        ...rec,
        key: targetKey,
        userId: targetUserId,
        workspaceId: targetWorkspaceId
      })
      importedCount += 1
    }
  }

  const localStorage = getWebStorageSafe('localStorage', deps)
  const sessionStorage = getWebStorageSafe('sessionStorage', deps)

  for (const entry of parsed.webStorage) {
    if (!entry || typeof entry.key !== 'string' || !entry.key.trim()) continue
    if (isProtectedAuthKey(entry.key)) {
      strippedProtectedKeysCount += 1
      continue
    }

    const storage = entry.area === 'localStorage' ? localStorage : sessionStorage
    if (!storage) continue

    let targetKey = entry.key
    if (remap) {
      const remapped = remapWebKeyIfNeeded(entry.key, opts.currentNamespace)
      targetKey = remapped.key
      if (remapped.remapped) remappedCount += 1
    }

    try {
      const existing = storage.getItem(targetKey)
      if (existing !== null && mode === 'merge_skip') {
        skippedCount += 1
        continue
      }
      storage.setItem(targetKey, entry.value)
      importedCount += 1
    } catch {
      skippedCount += 1
    }
  }

  return {
    importedCount,
    skippedCount,
    strippedProtectedKeysCount,
    remappedCount
  }
}
