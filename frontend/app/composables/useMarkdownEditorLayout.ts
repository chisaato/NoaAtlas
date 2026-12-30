import type { ComputedRef, Ref } from 'vue'

export function useMarkdownEditorLayout(options: {
  placeholder: () => string | undefined
  minRows: () => number | undefined
  isCompact: ComputedRef<boolean>
  isDocument: ComputedRef<boolean>
  sourceMode: Ref<boolean>
  textareaRef: ComputedRef<HTMLTextAreaElement | null>
}) {
  const effectivePlaceholder = computed(() => {
    const custom = options.placeholder()
    if (custom) return custom
    if (options.isCompact.value) return '发表评论… 支持 Markdown、#42 任务引用与粘贴图片'
    if (options.isDocument.value) return '添加任务描述…（支持 Markdown、粘贴图片与 #42 引用）'
    return '输入任务描述（支持 Markdown、粘贴图片、- [ ] 待办项、#42 任务引用）...'
  })

  const editorMinHeightClass = computed(() => {
    if (options.isCompact.value) return 'min-h-14'
    if (options.isDocument.value) return 'min-h-36 pb-10'
    if ((options.minRows() ?? 7) >= 10) return 'min-h-56 pb-8'
    return 'min-h-36 pb-8'
  })

  const supportsFieldSizing = computed(() =>
    typeof CSS !== 'undefined' && typeof CSS.supports === 'function' && CSS.supports('field-sizing', 'content')
  )

  function autoResizeTextarea() {
    if (!options.sourceMode.value) return
    if (options.isCompact.value && supportsFieldSizing.value) return
    const el = options.textareaRef.value
    if (!el) return
    el.style.height = 'auto'
    el.style.height = `${el.scrollHeight}px`
  }

  return {
    effectivePlaceholder,
    editorMinHeightClass,
    autoResizeTextarea
  }
}
