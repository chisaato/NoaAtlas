import type { TaskPriority } from '~/types/atlas'

export interface ComposerDraft {
  title: string
  descriptionMd: string
  projectId: string
  priority: TaskPriority
  cycleId: string
  emoji: string
  labelIds?: string[]
  continuousAdd: boolean
}

export const COMPOSER_NONE_VALUE = '__NONE__'
export const MOBILE_COMPOSER_BREAKPOINT = 768

export function getComposerTargetMode(viewportWidth: number): 'modal' | 'page' {
  return viewportWidth < MOBILE_COMPOSER_BREAKPOINT ? 'page' : 'modal'
}

export function resetComposerDraftAfterCreate(draft: ComposerDraft): ComposerDraft {
  if (draft.continuousAdd) {
    return {
      ...draft,
      title: '',
      descriptionMd: '',
      emoji: COMPOSER_NONE_VALUE,
      labelIds: []
    }
  }
  return {
    ...draft,
    title: '',
    descriptionMd: '',
    emoji: COMPOSER_NONE_VALUE,
    labelIds: [],
    continuousAdd: false
  }
}

export function isComposerSubmitShortcut(e: {
  key: string
  metaKey: boolean
  ctrlKey: boolean
  isComposing?: boolean
  keyCode?: number
}): boolean {
  if (e.isComposing || e.keyCode === 229) return false
  return e.key === 'Enter' && (e.metaKey || e.ctrlKey)
}
