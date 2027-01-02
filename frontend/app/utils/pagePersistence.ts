import type { ComposerDraft } from './taskComposer'
import type { TaskSortDir, TaskSortField } from './taskSorting'
import { deleteOfflineRecord, readOfflineRecord, writeOfflineRecord } from './offlineDb'

export const PERSIST_PREFIX = 'noa_atlas_persist:'
export const SESSION_PREFIX = 'noa_atlas_session:'
export const MARKDOWN_MODE_SESSION_KEY = `${SESSION_PREFIX}markdown_mode`
export const INDEX_SESSION_TTL_MS = 24 * 60 * 60 * 1000
export const SCROLL_POSITION_TTL_MS = 24 * 60 * 60 * 1000
export const SCROLL_POSITION_MAX_ENTRIES = 40
export const LAST_ROUTE_DEFAULT_TTL_MS = 30 * 60 * 1000
export const LAST_ROUTE_DRAFT_TTL_MS = 24 * 60 * 60 * 1000

import type { TaskGroupAxis } from './taskGrouping'

export interface PersistedWorkspaceViewState {
  scopeKind: 'project' | 'cycle'
  scopeId?: string
  displayMode: 'list' | 'board' | 'starmap'
  groupBy: TaskGroupAxis
  columnAxis: 'category' | 'state' | 'priority'
  compactDensity: boolean
  sortField: TaskSortField
  sortDir: TaskSortDir
  quickFilter: 'all' | 'active' | 'open'
  readyOnly: boolean
  activeViewId?: string
  appliedJql: string
  selectedLabelIds?: string[]
}

export interface PersistedIndexSessionState {
  searchText: string
  mobileSearchOpen: boolean
  showJqlEditor: boolean
  jqlInput: string
  listPage?: number
  listPageSize?: 20 | 50 | 100
  updatedAt?: number
}

export type TaskDetailDirtyField = 'title' | 'description' | 'comment' | 'childTitle'

export interface PersistedTaskDetailDraft {
  title?: string
  descriptionMd?: string
  comment?: string
  childTitle?: string
  dirtyFields: TaskDetailDirtyField[]
  updatedAt: number
}

export interface PersistedScrollPosition {
  top: number
  left: number
  updatedAt?: number
}

export interface PersistedLastRoute {
  fullPath: string
  taskId?: string
  updatedAt: number
}

export interface PersistedSettingsDraft {
  fields: Record<string, string | boolean>
  updatedAt: number
}

function getLocalStorageSafe(): Storage | null {
  if (typeof window === 'undefined') return null
  try {
    return window.localStorage
  } catch {
    return null
  }
}

function getSessionStorageSafe(): Storage | null {
  if (typeof window === 'undefined') return null
  try {
    return window.sessionStorage
  } catch {
    return null
  }
}

function scopedStorageKey(prefix: string, userId: string, workspaceId: string, localKey: string): string {
  return `${prefix}${userId}:${workspaceId}:${localKey}`
}

function readJson<T>(storage: Storage | null, key: string): T | null {
  if (!storage) return null
  try {
    const raw = storage.getItem(key)
    if (!raw) return null
    return JSON.parse(raw) as T
  } catch {
    return null
  }
}

function writeJson(storage: Storage | null, key: string, value: unknown) {
  if (!storage) return
  try {
    storage.setItem(key, JSON.stringify(value))
  } catch {
    // 忽略配额或隐私模式异常
  }
}

function removeKey(storage: Storage | null, key: string) {
  if (!storage) return
  try {
    storage.removeItem(key)
  } catch {
    // 忽略受限存储模式异常
  }
}

export function clearAtlasPersistenceStorage() {
  for (const storage of [getLocalStorageSafe(), getSessionStorageSafe()]) {
    if (!storage) continue
    try {
      const toRemove: string[] = []
      for (let i = 0; i < storage.length; i++) {
        const k = storage.key(i)
        if (k && (k.startsWith(PERSIST_PREFIX) || k.startsWith(SESSION_PREFIX))) {
          toRemove.push(k)
        }
      }
      for (const k of toRemove) {
        storage.removeItem(k)
      }
    } catch {
      // 忽略受限存储模式异常
    }
  }
}

export function isComposerDraftNonEmpty(draft: Partial<ComposerDraft> | null | undefined): boolean {
  if (!draft) return false
  return Boolean(
    draft.title?.trim()
    || draft.descriptionMd?.trim()
  )
}

export function mergeTaskDetailWithDraft<T extends { title: string; descriptionMd: string | null }>(
  serverTask: T,
  draft: PersistedTaskDetailDraft | null | undefined
): {
  title: string
  descriptionMd: string
  comment: string
  childTitle: string
  dirtyFields: TaskDetailDirtyField[]
} {
  const dirty = new Set<TaskDetailDirtyField>(draft?.dirtyFields ?? [])
  return {
    title: dirty.has('title') && draft?.title !== undefined ? draft.title : serverTask.title,
    descriptionMd: dirty.has('description') && draft?.descriptionMd !== undefined ? draft.descriptionMd : (serverTask.descriptionMd ?? ''),
    comment: dirty.has('comment') && draft?.comment !== undefined ? draft.comment : '',
    childTitle: dirty.has('childTitle') && draft?.childTitle !== undefined ? draft.childTitle : '',
    dirtyFields: Array.from(dirty)
  }
}

export function readPersistedViewState(userId: string, workspaceId: string): PersistedWorkspaceViewState | null {
  return readJson<PersistedWorkspaceViewState>(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'viewState')
  )
}

export function writePersistedViewState(userId: string, workspaceId: string, state: PersistedWorkspaceViewState) {
  writeJson(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'viewState'),
    state
  )
  void writeOfflineRecord('pageStates', userId, workspaceId, 'viewState', state)
}

function isTimestampFresh(updatedAt: unknown, ttlMs: number, now: number): boolean {
  if (typeof updatedAt !== 'number' || !Number.isFinite(updatedAt)) return true
  return now - updatedAt <= ttlMs
}

function pruneScrollPositions(storage: Storage, userId: string, workspaceId: string) {
  const prefix = scopedStorageKey(SESSION_PREFIX, userId, workspaceId, 'scroll:')
  const entries: Array<{ key: string; updatedAt: number }> = []
  try {
    for (let i = 0; i < storage.length; i++) {
      const k = storage.key(i)
      if (!k || !k.startsWith(prefix)) continue
      const parsed = readJson<PersistedScrollPosition>(storage, k)
      entries.push({ key: k, updatedAt: typeof parsed?.updatedAt === 'number' ? parsed.updatedAt : 0 })
    }
    if (entries.length <= SCROLL_POSITION_MAX_ENTRIES) return
    entries.sort((a, b) => a.updatedAt - b.updatedAt)
    const removeCount = entries.length - SCROLL_POSITION_MAX_ENTRIES
    for (let i = 0; i < removeCount; i++) {
      storage.removeItem(entries[i]!.key)
    }
  } catch {
    // 忽略受限存储模式异常
  }
}

export function readIndexSessionState(userId: string, workspaceId: string, now = Date.now()): PersistedIndexSessionState | null {
  const key = scopedStorageKey(SESSION_PREFIX, userId, workspaceId, 'indexSession')
  const local = getLocalStorageSafe()
  const fromLocal = readJson<PersistedIndexSessionState>(local, key)
  if (fromLocal) {
    if (!isTimestampFresh(fromLocal.updatedAt, INDEX_SESSION_TTL_MS, now)) {
      removeKey(local, key)
      return null
    }
    return fromLocal
  }
  const session = getSessionStorageSafe()
  const fromSession = readJson<PersistedIndexSessionState>(session, key)
  if (!fromSession) return null
  if (!isTimestampFresh(fromSession.updatedAt, INDEX_SESSION_TTL_MS, now)) {
    removeKey(session, key)
    return null
  }
  return fromSession
}

export function writeIndexSessionState(userId: string, workspaceId: string, state: PersistedIndexSessionState, now = Date.now()) {
  const key = scopedStorageKey(SESSION_PREFIX, userId, workspaceId, 'indexSession')
  writeJson(getLocalStorageSafe(), key, { ...state, updatedAt: now })
}

export function readScrollPosition(userId: string, workspaceId: string, viewKey: string, now = Date.now()): PersistedScrollPosition | null {
  const key = scopedStorageKey(SESSION_PREFIX, userId, workspaceId, `scroll:${viewKey}`)
  const local = getLocalStorageSafe()
  const fromLocal = readJson<PersistedScrollPosition>(local, key)
  if (fromLocal) {
    if (!isTimestampFresh(fromLocal.updatedAt, SCROLL_POSITION_TTL_MS, now)) {
      removeKey(local, key)
      return null
    }
    return fromLocal
  }
  const session = getSessionStorageSafe()
  const fromSession = readJson<PersistedScrollPosition>(session, key)
  if (!fromSession) return null
  if (!isTimestampFresh(fromSession.updatedAt, SCROLL_POSITION_TTL_MS, now)) {
    removeKey(session, key)
    return null
  }
  return fromSession
}

export function writeScrollPosition(userId: string, workspaceId: string, viewKey: string, pos: PersistedScrollPosition, now = Date.now()) {
  const local = getLocalStorageSafe()
  if (!local) return
  const key = scopedStorageKey(SESSION_PREFIX, userId, workspaceId, `scroll:${viewKey}`)
  writeJson(local, key, { ...pos, updatedAt: now })
  pruneScrollPositions(local, userId, workspaceId)
}

function isRestorableRoutePath(fullPath: string): boolean {
  if (!fullPath.startsWith('/') || fullPath.startsWith('//')) return false
  const pathname = fullPath.split('?')[0]?.split('#')[0] ?? fullPath
  if (!pathname || pathname === '/') return false
  if (
    pathname === '/login'
    || pathname === '/setup'
    || pathname === '/share-target'
    || pathname.startsWith('/auth/')
  ) {
    return false
  }
  return true
}

export function readLastActiveRoute(userId: string, workspaceId: string): PersistedLastRoute | null {
  return readJson<PersistedLastRoute>(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'lastRoute')
  )
}

export function writeLastActiveRoute(
  userId: string,
  workspaceId: string,
  route: { fullPath: string; taskId?: string },
  now = Date.now()
) {
  const key = scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'lastRoute')
  if (!isRestorableRoutePath(route.fullPath)) {
    removeKey(getLocalStorageSafe(), key)
    return
  }
  writeJson(getLocalStorageSafe(), key, {
    fullPath: route.fullPath,
    taskId: route.taskId,
    updatedAt: now
  } satisfies PersistedLastRoute)
}

export function clearLastActiveRoute(userId: string, workspaceId: string) {
  removeKey(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'lastRoute')
  )
}

export function isComposerRoutePath(pathname: string): boolean {
  if (pathname === '/tasks/new') return true
  return /^\/w\/[^/]+\/tasks\/new$/.test(pathname)
}

export function extractTaskRouteKeyFromPath(pathname: string): string | null {
  const match = pathname.match(/^(?:\/w\/[^/]+)?\/tasks\/([^/]+)$/)
  if (!match?.[1] || match[1] === 'new') return null
  try {
    return decodeURIComponent(match[1])
  } catch {
    return match[1]
  }
}

export function shouldRestorePwaRoute(params: {
  isStandalone: boolean
  currentFullPath: string
  hasSessionBootMarker: boolean
  savedRoute: PersistedLastRoute | null
  hasComposerDraft: boolean
  hasTaskDetailDraft: boolean
  now?: number
}): string | null {
  if (!params.isStandalone || params.hasSessionBootMarker) return null
  if (params.currentFullPath !== '/') return null
  const saved = params.savedRoute
  if (!saved || !isRestorableRoutePath(saved.fullPath)) return null
  const now = params.now ?? Date.now()
  if (typeof saved.updatedAt !== 'number' || !Number.isFinite(saved.updatedAt)) return null
  const age = now - saved.updatedAt
  if (age < 0) return null

  const pathname = saved.fullPath.split('?')[0]?.split('#')[0] ?? saved.fullPath
  let maxAge = LAST_ROUTE_DEFAULT_TTL_MS
  if (isComposerRoutePath(pathname) && params.hasComposerDraft) {
    maxAge = LAST_ROUTE_DRAFT_TTL_MS
  } else if (extractTaskRouteKeyFromPath(pathname) && params.hasTaskDetailDraft) {
    maxAge = LAST_ROUTE_DRAFT_TTL_MS
  }
  return age <= maxAge ? saved.fullPath : null
}

export async function readPersistedViewStateFromOfflineDb(userId: string, workspaceId: string): Promise<PersistedWorkspaceViewState | null> {
  const rec = await readOfflineRecord<PersistedWorkspaceViewState>('pageStates', userId, workspaceId, 'viewState')
  return rec?.value ?? null
}

export async function readComposerDraftFromOfflineDb(userId: string, workspaceId: string): Promise<ComposerDraft | null> {
  const rec = await readOfflineRecord<ComposerDraft>('drafts', userId, workspaceId, 'composerDraft')
  return rec?.value ?? null
}

export async function readTaskDetailDraftFromOfflineDb(userId: string, workspaceId: string, taskId: string): Promise<PersistedTaskDetailDraft | null> {
  const rec = await readOfflineRecord<PersistedTaskDetailDraft>('drafts', userId, workspaceId, `taskDraft:${taskId}`)
  return rec?.value ?? null
}

export function readMarkdownEditorMode(): 'live' | 'split' | 'source' | null {
  const storage = getSessionStorageSafe()
  if (!storage) return null
  try {
    const val = storage.getItem(MARKDOWN_MODE_SESSION_KEY)
    if (val === 'live' || val === 'split' || val === 'source') return val
    return null
  } catch {
    return null
  }
}

export function writeMarkdownEditorMode(mode: 'live' | 'split' | 'source') {
  const storage = getSessionStorageSafe()
  if (!storage) return
  try {
    storage.setItem(MARKDOWN_MODE_SESSION_KEY, mode)
  } catch {
    // 忽略受限存储模式异常
  }
}

export function readComposerDraft(userId: string, workspaceId: string): ComposerDraft | null {
  return readJson<ComposerDraft>(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'composerDraft')
  )
}

export function writeComposerDraft(userId: string, workspaceId: string, draft: ComposerDraft) {
  const key = scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'composerDraft')
  if (!isComposerDraftNonEmpty(draft)) {
    removeKey(getLocalStorageSafe(), key)
    void deleteOfflineRecord('drafts', userId, workspaceId, 'composerDraft')
    return
  }
  writeJson(getLocalStorageSafe(), key, draft)
  void writeOfflineRecord('drafts', userId, workspaceId, 'composerDraft', draft)
}

export function clearComposerDraftStorage(userId: string, workspaceId: string) {
  removeKey(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, 'composerDraft')
  )
  void deleteOfflineRecord('drafts', userId, workspaceId, 'composerDraft')
}

export function readTaskDetailDraft(userId: string, workspaceId: string, taskId: string): PersistedTaskDetailDraft | null {
  return readJson<PersistedTaskDetailDraft>(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, `taskDraft:${taskId}`)
  )
}

export function writeTaskDetailDraft(userId: string, workspaceId: string, taskId: string, draft: PersistedTaskDetailDraft) {
  const key = scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, `taskDraft:${taskId}`)
  if (draft.dirtyFields.length === 0) {
    removeKey(getLocalStorageSafe(), key)
    void deleteOfflineRecord('drafts', userId, workspaceId, `taskDraft:${taskId}`)
    return
  }
  writeJson(getLocalStorageSafe(), key, draft)
  void writeOfflineRecord('drafts', userId, workspaceId, `taskDraft:${taskId}`, draft)
}

export function clearTaskDetailDraft(userId: string, workspaceId: string, taskId: string) {
  removeKey(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, `taskDraft:${taskId}`)
  )
  void deleteOfflineRecord('drafts', userId, workspaceId, `taskDraft:${taskId}`)
}

export function readSettingsDraft(userId: string, workspaceId: string, draftKey: string): PersistedSettingsDraft | null {
  return readJson<PersistedSettingsDraft>(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, `settingsDraft:${draftKey}`)
  )
}

export function writeSettingsDraft(userId: string, workspaceId: string, draftKey: string, fields: Record<string, string | boolean>) {
  const value: PersistedSettingsDraft = { fields, updatedAt: Date.now() }
  writeJson(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, `settingsDraft:${draftKey}`),
    value
  )
  void writeOfflineRecord('drafts', userId, workspaceId, `settingsDraft:${draftKey}`, value)
}

export function clearSettingsDraft(userId: string, workspaceId: string, draftKey: string) {
  removeKey(
    getLocalStorageSafe(),
    scopedStorageKey(PERSIST_PREFIX, userId, workspaceId, `settingsDraft:${draftKey}`)
  )
  void deleteOfflineRecord('drafts', userId, workspaceId, `settingsDraft:${draftKey}`)
}
