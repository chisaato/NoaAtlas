import { Extension } from '@tiptap/core'
import { Plugin, PluginKey } from '@tiptap/pm/state'

export interface TaskAutocompleteState {
  active: boolean
  query: string
  range: { from: number; to: number } | null
  rect: { top: number; left: number; bottom: number; right: number } | null
}

export interface TaskAutocompleteOptions {
  onStateChange: (state: TaskAutocompleteState) => void
  onKeyDown: (event: KeyboardEvent) => boolean
}

const taskAutocompletePluginKey = new PluginKey('atlasTaskAutocomplete')
const HASH_TRIGGER_REGEX = /(?:^|\s)#([^\s#]*)$/

export function matchTaskAutocompleteTrigger(textBefore: string): { query: string; matchLength: number } | null {
  const match = HASH_TRIGGER_REGEX.exec(textBefore)
  if (!match) return null
  const query = match[1] ?? ''
  // 包含前导 '#'
  return { query, matchLength: query.length + 1 }
}

export interface InsertTaskReferenceEditor {
  chain: () => {
    focus: () => {
      insertContentAt: (range: { from: number; to: number }, value: string) => {
        run: () => boolean
      }
    }
  }
}

export function insertTaskReference(
  editor: InsertTaskReferenceEditor,
  range: { from: number; to: number },
  displayKey: string
) {
  editor
    .chain()
    .focus()
    .insertContentAt(range, `${displayKey} `)
    .run()
}

export function createTaskAutocompleteExtension(options: TaskAutocompleteOptions) {
  let isActive = false
  let lastSignature = ''

  function emitState(next: TaskAutocompleteState) {
    const sig = next.active && next.range && next.rect
      ? `1:${next.query}:${next.range.from}:${next.range.to}:${Math.round(next.rect.top)}:${Math.round(next.rect.left)}`
      : '0'
    if (sig === lastSignature) return
    lastSignature = sig
    isActive = next.active
    options.onStateChange(next)
  }

  return Extension.create({
    name: 'atlasTaskAutocomplete',
    addProseMirrorPlugins() {
      return [
        new Plugin({
          key: taskAutocompletePluginKey,
          view() {
            return {
              update(view) {
                if (!view.editable || !view.hasFocus()) {
                  emitState({ active: false, query: '', range: null, rect: null })
                  return
                }
                const { selection } = view.state
                if (!selection.empty) {
                  emitState({ active: false, query: '', range: null, rect: null })
                  return
                }
                const { $from } = selection
                if ($from.parent.type.name === 'codeBlock') {
                  emitState({ active: false, query: '', range: null, rect: null })
                  return
                }
                if ($from.marks().some(m => m.type.name === 'code')) {
                  emitState({ active: false, query: '', range: null, rect: null })
                  return
                }

                const textBefore = $from.parent.textBetween(0, $from.parentOffset, '\uFFFC', '\uFFFC')
                const matched = matchTaskAutocompleteTrigger(textBefore)
                if (!matched) {
                  emitState({ active: false, query: '', range: null, rect: null })
                  return
                }

                const to = $from.pos
                const from = to - matched.matchLength
                const coords = view.coordsAtPos(from)
                emitState({
                  active: true,
                  query: matched.query,
                  range: { from, to },
                  rect: {
                    top: coords.top,
                    left: coords.left,
                    bottom: coords.bottom,
                    right: coords.right
                  }
                })
              },
              destroy() {
                emitState({ active: false, query: '', range: null, rect: null })
              }
            }
          },
          props: {
            handleKeyDown(_view, event) {
              if (!isActive) return false
              if (event.isComposing || event.keyCode === 229) return false
              return options.onKeyDown(event)
            }
          }
        })
      ]
    }
  })
}
