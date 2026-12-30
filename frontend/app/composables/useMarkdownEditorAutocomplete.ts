import type { Editor } from '@tiptap/core'
import type { TaskSuggestItem } from '~/types/atlas'
import {
  insertTaskReference,
  type TaskAutocompleteState
} from '~/utils/taskAutocompleteExtension'

export function useMarkdownEditorAutocomplete(options: {
  getEditor: () => Editor | null
  onMarkdownChanged: (nextMd: string) => void
}) {
  const autocompleteState = reactive<TaskAutocompleteState>({
    active: false,
    query: '',
    range: null,
    rect: null
  })

  function closeAutocomplete() {
    autocompleteState.active = false
    autocompleteState.query = ''
    autocompleteState.range = null
    autocompleteState.rect = null
  }

  function updateAutocompleteState(next: TaskAutocompleteState) {
    autocompleteState.active = next.active
    autocompleteState.query = next.query
    autocompleteState.range = next.range
    autocompleteState.rect = next.rect
  }

  function handleAutocompleteSelect(item: TaskSuggestItem) {
    const editor = options.getEditor()
    const range = autocompleteState.range
    closeAutocomplete()
    if (!editor || !range) return
    insertTaskReference(editor, range, item.displayKey)
    options.onMarkdownChanged(editor.getMarkdown())
  }

  return {
    autocompleteState,
    closeAutocomplete,
    updateAutocompleteState,
    handleAutocompleteSelect
  }
}
