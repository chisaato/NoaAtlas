import {
  COMPOSER_NONE_VALUE,
  getComposerTargetMode,
  resetComposerDraftAfterCreate,
  type ComposerDraft
} from '~/utils/taskComposer'
import { getWorkspaceNewTaskPath } from '~/utils/workspaceRoutes'
import {
  clearComposerDraftStorage,
  isComposerDraftNonEmpty,
  readComposerDraft,
  readComposerDraftFromOfflineDb,
  writeComposerDraft
} from '~/utils/pagePersistence'

export interface CreateTaskPayload {
  title: string
  projectId?: string
  priority: ComposerDraft['priority']
  cycleId?: string
  emoji?: string
  descriptionMd?: string
  labelIds?: string[]
  continuousAdd: boolean
}

export function useTaskComposer() {
  const router = useRouter()
  const cache = useAtlasCache()

  const draft = useState<ComposerDraft>('atlas-task-composer-draft', () => ({
    title: '',
    descriptionMd: '',
    projectId: '',
    priority: 'Medium',
    cycleId: COMPOSER_NONE_VALUE,
    emoji: COMPOSER_NONE_VALUE,
    labelIds: [],
    continuousAdd: false
  }))

  const draftRestored = useState<boolean>('atlas-task-composer-restored', () => false)
  const draftHydrated = useState<boolean>('atlas-task-composer-hydrated', () => false)
  const preserveOnNextPageOpen = useState<boolean>('atlas-task-composer-preserve', () => false)
  const preparedByOpenComposer = useState<boolean>('atlas-task-composer-prepared', () => false)
  const watcherBound = useState<boolean>('atlas-task-composer-watcher', () => false)

  function applyStoredDraft(stored: ComposerDraft) {
    draft.value = {
      title: stored.title ?? '',
      descriptionMd: stored.descriptionMd ?? '',
      projectId: stored.projectId ?? '',
      priority: stored.priority ?? 'Medium',
      cycleId: stored.cycleId ?? COMPOSER_NONE_VALUE,
      emoji: stored.emoji ?? COMPOSER_NONE_VALUE,
      labelIds: Array.isArray(stored.labelIds) ? stored.labelIds : [],
      continuousAdd: Boolean(stored.continuousAdd)
    }
    draftRestored.value = true
  }

  function flushComposerDraft() {
    if (!draftHydrated.value && !isComposerDraftNonEmpty(draft.value)) return
    const ns = cache.resolveNamespace()
    if (!ns) return
    writeComposerDraft(ns.userId, ns.workspaceId, draft.value)
    if (!isComposerDraftNonEmpty(draft.value)) {
      draftRestored.value = false
    }
  }

  function hydrateStoredDraft(): boolean {
    const ns = cache.resolveNamespace()
    if (!ns) return false
    draftHydrated.value = true
    const stored = readComposerDraft(ns.userId, ns.workspaceId)
    if (!stored || !isComposerDraftNonEmpty(stored)) return false
    applyStoredDraft(stored)
    return true
  }

  async function hydrateStoredDraftAsync(): Promise<boolean> {
    if (isComposerDraftNonEmpty(draft.value)) return true
    const ns = cache.resolveNamespace()
    if (!ns) return false
    draftHydrated.value = true
    const stored = readComposerDraft(ns.userId, ns.workspaceId)
      ?? await readComposerDraftFromOfflineDb(ns.userId, ns.workspaceId)
    if (!stored || !isComposerDraftNonEmpty(stored)) return false
    if (isComposerDraftNonEmpty(draft.value)) return true
    applyStoredDraft(stored)
    return true
  }

  if (typeof window !== 'undefined' && !draftHydrated.value && !isComposerDraftNonEmpty(draft.value)) {
    hydrateStoredDraft()
  }

  if (typeof window !== 'undefined' && !watcherBound.value) {
    watcherBound.value = true
    // 脱离组件生命周期，确保跨路由切到 /tasks/new 或切后台时草稿变更仍持续写入持久化存储
    const scope = effectScope(true)
    scope.run(() => {
      watch(
        draft,
        (val) => {
          if (!draftHydrated.value && !isComposerDraftNonEmpty(val)) return
          const ns = cache.resolveNamespace()
          if (!ns) return
          writeComposerDraft(ns.userId, ns.workspaceId, val)
          if (!isComposerDraftNonEmpty(val)) {
            draftRestored.value = false
          }
        },
        { deep: true }
      )
      const onHide = () => flushComposerDraft()
      window.addEventListener('pagehide', onHide)
      document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'hidden') onHide()
      })
    })
  }

  function initDraft(defaults?: { projectId?: string; cycleId?: string; keepExisting?: boolean }) {
    // 已有非空草稿时绝不无条件清空：先检查内存草稿，再检查本地持久化草稿
    if (defaults?.keepExisting || isComposerDraftNonEmpty(draft.value)) {
      if (cache.resolveNamespace()) {
        draftHydrated.value = true
      }
      if (!draft.value.projectId && defaults?.projectId) {
        draft.value.projectId = defaults.projectId
      }
      if (!defaults?.keepExisting && isComposerDraftNonEmpty(draft.value)) {
        draftRestored.value = true
      }
      return
    }

    if (hydrateStoredDraft()) {
      if (!draft.value.projectId && defaults?.projectId) {
        draft.value.projectId = defaults.projectId
      }
      return
    }

    draftRestored.value = false
    draft.value = {
      title: '',
      descriptionMd: '',
      projectId: defaults?.projectId ?? '',
      priority: 'Medium',
      cycleId: defaults?.cycleId ?? COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      labelIds: [],
      continuousAdd: false
    }
  }

  function clearDraft(defaults?: { projectId?: string; cycleId?: string }) {
    const ns = cache.resolveNamespace()
    if (ns) {
      clearComposerDraftStorage(ns.userId, ns.workspaceId)
    }
    draftRestored.value = false
    draft.value = {
      title: '',
      descriptionMd: '',
      projectId: defaults?.projectId ?? draft.value.projectId ?? '',
      priority: 'Medium',
      cycleId: defaults?.cycleId ?? COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      labelIds: [],
      continuousAdd: false
    }
  }

  function resetAfterCreate() {
    const ns = cache.resolveNamespace()
    if (ns) {
      clearComposerDraftStorage(ns.userId, ns.workspaceId)
    }
    draftRestored.value = false
    draft.value = resetComposerDraftAfterCreate(draft.value)
  }

  function markPreserveDraft() {
    preserveOnNextPageOpen.value = true
  }

  function consumePreserveFlag(): boolean {
    const val = preserveOnNextPageOpen.value
    preserveOnNextPageOpen.value = false
    return val
  }

  function consumePreparedFlag(): boolean {
    const val = preparedByOpenComposer.value
    preparedByOpenComposer.value = false
    return val
  }

  function resolveNewTaskPath(): string {
    const ws = useAtlasWorkspace()
    const wsId = ws.activeWorkspaceId.value ?? ws.activeWorkspace.value?.id
    return wsId ? getWorkspaceNewTaskPath(wsId) : '/tasks/new'
  }

  function openComposer(opts: {
    modalOpen: Ref<boolean>
    projectId?: string
    cycleId?: string
  }) {
    const isMobile = typeof window !== 'undefined' && getComposerTargetMode(window.innerWidth) === 'page'
    initDraft({ projectId: opts.projectId, cycleId: opts.cycleId })

    if (isMobile) {
      markPreserveDraft()
      const query: Record<string, string> = {}
      if (opts.projectId) query.projectId = opts.projectId
      if (opts.cycleId) query.cycleId = opts.cycleId
      void router.push({ path: resolveNewTaskPath(), query })
      return
    }

    preparedByOpenComposer.value = true
    opts.modalOpen.value = true
  }

  function expandModalToPage(modalOpen: Ref<boolean>) {
    markPreserveDraft()
    modalOpen.value = false
    void router.push(resolveNewTaskPath())
  }

  return {
    draft,
    draftRestored,
    draftHydrated,
    initDraft,
    hydrateStoredDraftAsync,
    flushComposerDraft,
    clearDraft,
    resetAfterCreate,
    markPreserveDraft,
    consumePreserveFlag,
    consumePreparedFlag,
    openComposer,
    expandModalToPage
  }
}
