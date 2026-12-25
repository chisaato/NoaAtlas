import {
  COMPOSER_NONE_VALUE,
  getComposerTargetMode,
  resetComposerDraftAfterCreate,
  type ComposerDraft
} from '~/utils/taskComposer'

export interface CreateTaskPayload {
  title: string
  projectId?: string
  priority: ComposerDraft['priority']
  cycleId?: string
  emoji?: string
  descriptionMd?: string
  continuousAdd: boolean
}

export function useTaskComposer() {
  const router = useRouter()
  const draft = useState<ComposerDraft>('atlas-task-composer-draft', () => ({
    title: '',
    descriptionMd: '',
    projectId: '',
    priority: 'Medium',
    cycleId: COMPOSER_NONE_VALUE,
    emoji: COMPOSER_NONE_VALUE,
    continuousAdd: false
  }))

  const preserveOnNextPageOpen = useState<boolean>('atlas-task-composer-preserve', () => false)
  const preparedByOpenComposer = useState<boolean>('atlas-task-composer-prepared', () => false)

  function initDraft(defaults?: { projectId?: string; cycleId?: string; keepExisting?: boolean }) {
    if (defaults?.keepExisting) {
      if (!draft.value.projectId && defaults.projectId) {
        draft.value.projectId = defaults.projectId
      }
      return
    }
    draft.value = {
      title: '',
      descriptionMd: '',
      projectId: defaults?.projectId ?? '',
      priority: 'Medium',
      cycleId: defaults?.cycleId ?? COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      continuousAdd: false
    }
  }

  function resetAfterCreate() {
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
      void router.push({ path: '/tasks/new', query })
      return
    }

    preparedByOpenComposer.value = true
    opts.modalOpen.value = true
  }

  function expandModalToPage(modalOpen: Ref<boolean>) {
    markPreserveDraft()
    modalOpen.value = false
    void router.push('/tasks/new')
  }

  return {
    draft,
    initDraft,
    resetAfterCreate,
    markPreserveDraft,
    consumePreserveFlag,
    consumePreparedFlag,
    openComposer,
    expandModalToPage
  }
}
