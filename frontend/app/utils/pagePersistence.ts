import type { ComposerDraft } from './taskComposer'
import type { TaskSortDir, TaskSortField } from './taskSorting'
import { deleteOfflineRecord, writeOfflineRecord } from './offlineDb'

export const PERSIST_PREFIX = 'noa_atlas_persist:'
export const SESSION_PREFIX = 'noa_atlas_session:'
export const MARKDOWN_MODE_SESSION_KEY = `${SESSION_PREFIX}markdown_mode`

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

export function readIndexSessionState(userId: string, workspaceId: string): PersistedIndexSessionState | null {
  return readJson<PersistedIndexSessionState>(
    getSessionStorageSafe(),
    scopedStorageKey(SESSION_PREFIX, userId, workspaceId, 'indexSession')
  )
}

export function writeIndexSessionState(userId: string, workspaceId: string, state: PersistedIndexSessionState) {
  writeJson(
    getSessionStorageSafe(),
    scopedStorageKey(SESSION_PREFIX, userId, workspaceId, 'indexSession'),
    state
  )
}

export function readScrollPosition(userId: string, workspaceId: string, viewKey: string): PersistedScrollPosition | null {
  return readJson<PersistedScrollPosition>(
    getSessionStorageSafe(),
    scopedStorageKey(SESSION_PREFIX, userId, workspaceId, `scroll:${viewKey}`)
  )
}

export function writeScrollPosition(userId: string, workspaceId: string, viewKey: string, pos: PersistedScrollPosition) {
  writeJson(
    getSessionStorageSafe(),
    scopedStorageKey(SESSION_PREFIX, userId, workspaceId, `scroll:${viewKey}`),
    pos
  )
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
