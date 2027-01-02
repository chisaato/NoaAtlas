import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { createAtlasAuthClient, type AuthSessionClearReason, type AuthStorageLike } from '../app/utils/authClient'
import { isTransientOfflineError } from '../app/utils/offlineOutbox'
import {
  INDEX_SESSION_TTL_MS,
  LAST_ROUTE_DEFAULT_TTL_MS,
  LAST_ROUTE_DRAFT_TTL_MS,
  SCROLL_POSITION_MAX_ENTRIES,
  SCROLL_POSITION_TTL_MS,
  isComposerDraftNonEmpty,
  mergeTaskDetailWithDraft,
  readIndexSessionState,
  readScrollPosition,
  extractTaskRouteKeyFromPath,
  isComposerRoutePath,
  shouldRestorePwaRoute,
  writeIndexSessionState,
  writeScrollPosition
} from '../app/utils/pagePersistence'
import { COMPOSER_NONE_VALUE } from '../app/utils/taskComposer'

function createMemoryStorage(): Storage {
  const map = new Map<string, string>()
  return {
    get length() { return map.size },
    clear() { map.clear() },
    getItem(key: string) { return map.get(key) ?? null },
    key(index: number) { return Array.from(map.keys())[index] ?? null },
    removeItem(key: string) { map.delete(key) },
    setItem(key: string, value: string) { map.set(key, value) }
  }
}

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

afterEach(() => {
  vi.unstubAllGlobals()
})

describe('pagePersistence helpers', () => {
  it('detects non-empty composer drafts accurately', () => {
    expect(isComposerDraftNonEmpty({
      title: '   ',
      descriptionMd: '',
      projectId: 'p1',
      priority: 'Medium',
      cycleId: COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      continuousAdd: false
    })).toBe(false)

    expect(isComposerDraftNonEmpty({
      title: '离线草稿标题',
      descriptionMd: '',
      projectId: 'p1',
      priority: 'Medium',
      cycleId: COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      continuousAdd: false
    })).toBe(true)

    expect(isComposerDraftNonEmpty({
      title: '',
      descriptionMd: '正文内容'
    })).toBe(true)
  })

  it('protects dirty task detail fields from being overwritten by SWR updates', () => {
    const serverTask = {
      title: '服务端新标题',
      descriptionMd: '服务端新正文'
    }

    const merged = mergeTaskDetailWithDraft(serverTask, {
      title: '本地编辑中标题',
      descriptionMd: '旧正文',
      comment: '未发评论',
      childTitle: '子任务草稿',
      dirtyFields: ['title', 'comment', 'childTitle'],
      updatedAt: Date.now()
    })

    // dirty 的标题、评论与子任务必须保留本地草稿
    expect(merged.title).toBe('本地编辑中标题')
    expect(merged.comment).toBe('未发评论')
    expect(merged.childTitle).toBe('子任务草稿')
    // 非 dirty 的正文同步服务端最新值
    expect(merged.descriptionMd).toBe('服务端新正文')
  })

  it('syncs all fields from server when no draft is dirty', () => {
    const merged = mergeTaskDetailWithDraft(
      { title: '云端标题', descriptionMd: '云端正文' },
      null
    )
    expect(merged).toEqual({
      title: '云端标题',
      descriptionMd: '云端正文',
      comment: '',
      childTitle: '',
      dirtyFields: []
    })
  })

  it('persists index session and scroll positions in localStorage with TTL and LRU cap', () => {
    const localStorage = createMemoryStorage()
    const sessionStorage = createMemoryStorage()
    vi.stubGlobal('window', { localStorage, sessionStorage })

    const t0 = 1_700_000_000_000
    writeIndexSessionState('u1', 'w1', {
      searchText: 'atlas',
      mobileSearchOpen: true,
      showJqlEditor: false,
      jqlInput: 'priority = High',
      listPage: 2,
      listPageSize: 50
    }, t0)
    sessionStorage.clear()
    expect(readIndexSessionState('u1', 'w1', t0 + 1000)?.searchText).toBe('atlas')
    expect(readIndexSessionState('u1', 'w1', t0 + INDEX_SESSION_TTL_MS + 1)).toBeNull()

    writeScrollPosition('u1', 'w1', 'index:list', { top: 320, left: 0 }, t0)
    sessionStorage.clear()
    expect(readScrollPosition('u1', 'w1', 'index:list', t0 + 1000)?.top).toBe(320)
    expect(readScrollPosition('u1', 'w1', 'index:list', t0 + SCROLL_POSITION_TTL_MS + 1)).toBeNull()

    for (let i = 0; i < SCROLL_POSITION_MAX_ENTRIES + 5; i++) {
      writeScrollPosition('u1', 'w1', `task:t${i}`, { top: i * 10, left: 0 }, t0 + i)
    }
    expect(readScrollPosition('u1', 'w1', 'task:t0', t0 + 100)).toBeNull()
    expect(readScrollPosition('u1', 'w1', `task:t${SCROLL_POSITION_MAX_ENTRIES + 4}`, t0 + 100)?.top)
      .toBe((SCROLL_POSITION_MAX_ENTRIES + 4) * 10)
  })

  it('restores PWA route only on standalone cold boot within allowed TTL windows', () => {
    const now = 1_700_000_000_000
    expect(shouldRestorePwaRoute({
      isStandalone: false,
      currentFullPath: '/',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: '/tasks/new', updatedAt: now - 1000 },
      hasComposerDraft: true,
      hasTaskDetailDraft: false,
      now
    })).toBeNull()

    expect(shouldRestorePwaRoute({
      isStandalone: true,
      currentFullPath: '/?capture=1',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: '/tasks/new', updatedAt: now - 1000 },
      hasComposerDraft: true,
      hasTaskDetailDraft: false,
      now
    })).toBeNull()

    expect(shouldRestorePwaRoute({
      isStandalone: true,
      currentFullPath: '/',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: '/tasks/new', updatedAt: now - LAST_ROUTE_DEFAULT_TTL_MS - 10_000 },
      hasComposerDraft: false,
      hasTaskDetailDraft: false,
      now
    })).toBeNull()

    expect(shouldRestorePwaRoute({
      isStandalone: true,
      currentFullPath: '/',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: '/tasks/new', updatedAt: now - LAST_ROUTE_DRAFT_TTL_MS + 60_000 },
      hasComposerDraft: true,
      hasTaskDetailDraft: false,
      now
    })).toBe('/tasks/new')

    expect(shouldRestorePwaRoute({
      isStandalone: true,
      currentFullPath: '/',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: '/tasks/ATLAS-96', taskId: 'id-96', updatedAt: now - LAST_ROUTE_DEFAULT_TTL_MS - 5000 },
      hasComposerDraft: false,
      hasTaskDetailDraft: true,
      now
    })).toBe('/tasks/ATLAS-96')

    expect(shouldRestorePwaRoute({
      isStandalone: true,
      currentFullPath: '/',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: '/login', updatedAt: now - 1000 },
      hasComposerDraft: false,
      hasTaskDetailDraft: false,
      now
    })).toBeNull()
  })

  it('treats AbortError as a transient offline error', () => {
    const abortErr = new Error('The operation was aborted')
    abortErr.name = 'AbortError'
    expect(isTransientOfflineError(abortErr)).toBe(true)
    expect(isTransientOfflineError(new Error('request canceled'))).toBe(true)
  })

  it('passes expired reason on 401 refresh failure and logout on explicit clearSession', async () => {
    const map = new Map<string, string>([['noa_atlas_refresh_token', 'stale-rt']])
    const storage: AuthStorageLike = {
      getItem: (k) => map.get(k) ?? null,
      setItem: (k, v) => { map.set(k, v) },
      removeItem: (k) => { map.delete(k) }
    }
    const reasons: Array<AuthSessionClearReason | undefined> = []
    const client = createAtlasAuthClient({
      storage,
      locks: null,
      createChannel: () => null,
      fetchImpl: async () => new Response(JSON.stringify({ error: 'expired' }), { status: 401 }),
      onSessionCleared: (reason) => { reasons.push(reason) }
    })

    const status = await client.refreshSession()
    expect(status).toBe('unauthorized')
    expect(reasons).toEqual(['expired'])

    client.clearSession()
    expect(reasons).toEqual(['expired', 'logout'])
  })

  it('enforces ATLAS-95 upload touch targets, mode toggle placement, and ATLAS-96 detail draft preservation guards', () => {
    const uploadSrc = readSource('app/components/EditorUploadActions.vue')
    expect(uploadSrc).toContain('min-h-10 min-w-10')
    const buttons = uploadSrc.match(/<UButton[\s\S]*?\/>/g) ?? []
    const imageBtn = buttons.find(b => b.includes('i-lucide-image')) ?? ''
    const cameraBtn = buttons.find(b => b.includes('i-lucide-camera')) ?? ''
    expect(imageBtn).toContain('min-h-10 min-w-10')
    expect(cameraBtn).toContain('min-h-10 min-w-10')
    expect(imageBtn).not.toMatch(/\s:?label=/)
    expect(cameraBtn).not.toMatch(/\s:?label=/)

    const editorSrc = readSource('app/components/LiveMarkdownEditor.vue')
    const toggleMatches = editorSrc.match(/data-editor-mode-toggle/g) ?? []
    expect(toggleMatches.length).toBe(3)
    expect(editorSrc).toContain('ml-auto flex items-center gap-1.5')

    const detailSrc = readSource('app/components/TaskDetailView.vue')
    const onTaskSwitchBlock = detailSrc.match(/onTaskSwitch:[\s\S]*?onBeforeFlush:/)?.[0] ?? ''
    expect(onTaskSwitchBlock).not.toContain('resetAfterSubmit')
    expect(onTaskSwitchBlock).not.toContain('resetComposer')
  })

  it('recognizes both legacy and workspace-scoped composer/task paths for PWA restore', () => {
    const wsId = '0195a000-0000-7000-8000-000000000001'
    expect(isComposerRoutePath('/tasks/new')).toBe(true)
    expect(isComposerRoutePath(`/w/${wsId}/tasks/new`)).toBe(true)
    expect(isComposerRoutePath(`/w/${wsId}/tasks/ATLAS-1`)).toBe(false)

    expect(extractTaskRouteKeyFromPath('/tasks/ATLAS-1')).toBe('ATLAS-1')
    expect(extractTaskRouteKeyFromPath(`/w/${wsId}/tasks/ATLAS-1`)).toBe('ATLAS-1')
    expect(extractTaskRouteKeyFromPath(`/w/${wsId}/tasks/new`)).toBeNull()

    const now = 1_700_000_000_000
    expect(shouldRestorePwaRoute({
      isStandalone: true,
      currentFullPath: '/',
      hasSessionBootMarker: false,
      savedRoute: { fullPath: `/w/${wsId}/tasks/ATLAS-1`, taskId: 't1', updatedAt: now - LAST_ROUTE_DEFAULT_TTL_MS - 1000 },
      hasComposerDraft: false,
      hasTaskDetailDraft: true,
      now
    })).toBe(`/w/${wsId}/tasks/ATLAS-1`)
  })
})
