import { Extension } from '@tiptap/core'
import Image from '@tiptap/extension-image'
import { Plugin, PluginKey } from '@tiptap/pm/state'
import { Decoration, DecorationSet } from '@tiptap/pm/view'
import type { EditorToolbarItem } from '@nuxt/ui'
import { isProtectedAttachmentUrl, isSafeMarkdownUrl } from './attachments'

export const TASK_REF_REGEX = /(?:^|(?<=\s))(?:#\d+|[A-Z]{2,12}-\d+)(?=\b)/g

export interface TaskRefMatch {
  key: string
  start: number
  end: number
}

export function findTaskReferences(text: string): TaskRefMatch[] {
  const matches: TaskRefMatch[] = []
  TASK_REF_REGEX.lastIndex = 0
  let match: RegExpExecArray | null
  while ((match = TASK_REF_REGEX.exec(text)) !== null) {
    matches.push({
      key: match[0],
      start: match.index,
      end: match.index + match[0].length
    })
  }
  return matches
}

// SWR 防冲刷与光标保护：仅当内容确有差异，且未处于活跃编辑聚焦态（或强制切换任务/重置）时同步外部 Markdown
export function shouldSyncExternalMarkdown(params: {
  externalValue: string
  localValue: string
  isFocused: boolean
  forceSync?: boolean
}): boolean {
  if (params.externalValue === params.localValue) {
    return false
  }
  if (params.isFocused && !params.forceSync) {
    return false
  }
  return true
}

export interface EditorMarkdownUpdateEvaluation {
  ignore: boolean
  nextBaselineSerialized: string | null
  nextHasUserEdited: boolean
  emittedValue: string | null
}

// 区分 TipTap 初始化/聚焦规范化回调与真实用户编辑，避免列表补空行等规范化差异触发幽灵 dirty
export function evaluateEditorMarkdownUpdate(params: {
  nextMarkdown: string
  rawModelValue: string
  localMarkdown: string
  baselineSerialized: string | null
  isFocused: boolean
  hasUserEdited: boolean
}): EditorMarkdownUpdateEvaluation {
  const { nextMarkdown, rawModelValue, localMarkdown, baselineSerialized, isFocused, hasUserEdited } = params

  if (!isFocused && !hasUserEdited) {
    return {
      ignore: true,
      nextBaselineSerialized: nextMarkdown,
      nextHasUserEdited: false,
      emittedValue: null
    }
  }

  if (baselineSerialized !== null && nextMarkdown === baselineSerialized) {
    if (localMarkdown !== rawModelValue || hasUserEdited) {
      return {
        ignore: false,
        nextBaselineSerialized: baselineSerialized,
        nextHasUserEdited: false,
        emittedValue: rawModelValue
      }
    }
    return {
      ignore: true,
      nextBaselineSerialized: baselineSerialized,
      nextHasUserEdited: false,
      emittedValue: null
    }
  }

  if (nextMarkdown === localMarkdown) {
    return {
      ignore: true,
      nextBaselineSerialized: baselineSerialized,
      nextHasUserEdited: hasUserEdited,
      emittedValue: null
    }
  }

  return {
    ignore: false,
    nextBaselineSerialized: baselineSerialized,
    nextHasUserEdited: true,
    emittedValue: nextMarkdown
  }
}

export function resolveFlushedEditorMarkdown(params: {
  sourceMode: boolean
  isFocused: boolean
  hasUserEdited: boolean
  rawModelValue: string
  localMarkdown: string
  baselineSerialized: string | null
  readSourceValue: () => string
  readEditorMarkdown: () => string
}): { value: string; shouldEmit: boolean } {
  const {
    sourceMode,
    isFocused,
    hasUserEdited,
    rawModelValue,
    localMarkdown,
    baselineSerialized,
    readSourceValue,
    readEditorMarkdown
  } = params

  if (sourceMode) {
    const next = readSourceValue()
    return {
      value: next,
      shouldEmit: next !== localMarkdown
    }
  }

  // 仅浏览未聚焦且未编辑时，绝不触发 editor.getMarkdown() 以免规范化补空行污染草稿
  if (!hasUserEdited && !isFocused) {
    return {
      value: localMarkdown,
      shouldEmit: false
    }
  }

  const next = readEditorMarkdown()
  if (baselineSerialized !== null && next === baselineSerialized) {
    return {
      value: rawModelValue,
      shouldEmit: localMarkdown !== rawModelValue
    }
  }

  return {
    value: next,
    shouldEmit: next !== localMarkdown
  }
}

export function extractImageFilesFromDataTransfer(dt: DataTransfer | null | undefined): File[] {
  if (!dt) return []
  const files: File[] = []
  if (dt.items && dt.items.length > 0) {
    for (const item of Array.from(dt.items)) {
      if (item.kind === 'file' && item.type.startsWith('image/')) {
        const file = item.getAsFile()
        if (file) files.push(file)
      }
    }
  }
  if (files.length === 0 && dt.files && dt.files.length > 0) {
    for (const file of Array.from(dt.files)) {
      if (file.type.startsWith('image/')) {
        files.push(file)
      }
    }
  }
  return files
}

export interface ProtectedImageExtensionOptions {
  apiBaseUrl: string
  fetchBlobUrl: (url: string) => Promise<string>
  onPreviewImage?: (payload: { url: string; alt: string; allImages: Array<{ url: string; alt: string }> }) => void
}

export function createProtectedImageExtension(options: ProtectedImageExtensionOptions) {
  return Image.extend({
    addNodeView() {
      return ({ node, editor }) => {
        const wrapper = document.createElement('span')
        wrapper.className = 'atlas-protected-image inline-block my-1.5 max-w-full align-bottom'
        wrapper.setAttribute('data-atlas-image', 'true')

        const img = document.createElement('img')
        img.className = 'rounded-lg border border-default max-h-96 max-w-full object-contain block cursor-zoom-in'
        img.loading = 'lazy'

        const status = document.createElement('span')
        status.className = 'hidden items-center gap-1.5 rounded-lg border border-default bg-elevated/60 px-2.5 py-1.5 text-xs text-muted'

        wrapper.appendChild(img)
        wrapper.appendChild(status)

        let currentRawSrc = ''
        let currentAlt = ''
        let currentBlobUrl: string | null = null
        let destroyed = false
        let loadToken = 0

        function collectAllImages(): Array<{ url: string; alt: string }> {
          const images: Array<{ url: string; alt: string }> = []
          editor.state.doc.descendants((n) => {
            if (n.type.name === 'image' && n.attrs.src) {
              images.push({
                url: String(n.attrs.src),
                alt: String(n.attrs.alt ?? '')
              })
            }
            return true
          })
          return images
        }

        const handlePreviewClick = (event: Event) => {
          if (!options.onPreviewImage || !currentRawSrc || !isSafeMarkdownUrl(currentRawSrc)) return
          event.preventDefault()
          event.stopPropagation()
          options.onPreviewImage({
            url: currentRawSrc,
            alt: currentAlt,
            allImages: collectAllImages()
          })
        }

        img.addEventListener('click', handlePreviewClick)

        function revokeCurrentBlob() {
          if (currentBlobUrl) {
            URL.revokeObjectURL(currentBlobUrl)
            currentBlobUrl = null
          }
        }

        function showStatus(text: string, isError = false) {
          img.classList.add('hidden')
          status.textContent = text
          status.classList.remove('hidden')
          status.classList.add('inline-flex')
          status.classList.toggle('text-error', isError)
          status.classList.toggle('text-muted', !isError)
        }

        function showImage(src: string, alt: string, title: string) {
          status.classList.add('hidden')
          status.classList.remove('inline-flex')
          img.classList.remove('hidden')
          img.src = src
          img.alt = alt
          if (title) {
            img.title = title
          } else {
            img.removeAttribute('title')
          }
        }

        async function applyNode(rawSrc: string, alt: string, title: string) {
          const normalized = (rawSrc || '').trim()
          currentAlt = alt
          if (normalized === currentRawSrc && (img.src || status.textContent)) {
            img.alt = alt
            if (title) img.title = title
            return
          }
          currentRawSrc = normalized
          const token = ++loadToken
          revokeCurrentBlob()

          if (!normalized || !isSafeMarkdownUrl(normalized)) {
            showStatus('图片地址不可用', true)
            return
          }

          if (!isProtectedAttachmentUrl(normalized, options.apiBaseUrl)) {
            showImage(normalized, alt, title)
            return
          }

          showStatus('图片加载中…')
          try {
            const blobUrl = await options.fetchBlobUrl(normalized)
            if (destroyed || token !== loadToken) {
              URL.revokeObjectURL(blobUrl)
              return
            }
            currentBlobUrl = blobUrl
            showImage(blobUrl, alt, title)
          } catch {
            if (destroyed || token !== loadToken) return
            showStatus(alt ? `受保护图片加载失败：${alt}` : '受保护图片加载失败', true)
          }
        }

        void applyNode(
          String(node.attrs.src ?? ''),
          String(node.attrs.alt ?? ''),
          String(node.attrs.title ?? '')
        )

        return {
          dom: wrapper,
          stopEvent(event) {
            // 阻止编辑器对图片节点的 mousedown/click 抢焦点，避免移动端点击放大时弹出软键盘
            return event.target === img && (event.type === 'mousedown' || event.type === 'click' || event.type === 'pointerdown')
          },
          update(updatedNode) {
            if (updatedNode.type.name !== 'image') return false
            void applyNode(
              String(updatedNode.attrs.src ?? ''),
              String(updatedNode.attrs.alt ?? ''),
              String(updatedNode.attrs.title ?? '')
            )
            return true
          },
          destroy() {
            destroyed = true
            loadToken += 1
            img.removeEventListener('click', handlePreviewClick)
            revokeCurrentBlob()
          }
        }
      }
    }
  }).configure({
    inline: false,
    allowBase64: false
  })
}

export interface TaskReferenceExtensionOptions {
  onNavigate: (taskKey: string) => void
}

const taskRefPluginKey = new PluginKey('atlasTaskReference')

export function createTaskReferenceExtension(options: TaskReferenceExtensionOptions) {
  return Extension.create({
    name: 'atlasTaskReference',
    addProseMirrorPlugins() {
      return [
        new Plugin({
          key: taskRefPluginKey,
          props: {
            decorations(state) {
              const decorations: Decoration[] = []
              state.doc.descendants((node, pos) => {
                if (node.type.name === 'codeBlock') {
                  return false
                }
                if (!node.isText || !node.text) {
                  return true
                }
                if (node.marks.some(m => m.type.name === 'code')) {
                  return true
                }
                const refs = findTaskReferences(node.text)
                for (const ref of refs) {
                  decorations.push(
                    Decoration.inline(pos + ref.start, pos + ref.end, {
                      class: 'atlas-task-ref',
                      'data-task-ref': ref.key,
                      title: 'Cmd/Ctrl + 点击跳转到任务'
                    })
                  )
                }
                return true
              })
              return DecorationSet.create(state.doc, decorations)
            },
            handleClick(view, _pos, event) {
              const target = event.target as HTMLElement | null
              const refEl = target?.closest<HTMLElement>('[data-task-ref]')
              const key = refEl?.getAttribute('data-task-ref')
              if (!key) return false
              // 只读态直接点击跳转；编辑态需 Cmd/Ctrl+Click 跳转，避免打断正常光标落点
              if (!view.editable || event.metaKey || event.ctrlKey) {
                event.preventDefault()
                options.onNavigate(key)
                return true
              }
              return false
            }
          }
        })
      ]
    }
  })
}

export const BUBBLE_TOOLBAR_ITEMS: EditorToolbarItem[][] = [
  [
    { kind: 'mark', mark: 'bold', icon: 'i-lucide-bold', tooltip: { text: '加粗' } },
    { kind: 'mark', mark: 'italic', icon: 'i-lucide-italic', tooltip: { text: '斜体' } },
    { kind: 'mark', mark: 'code', icon: 'i-lucide-code', tooltip: { text: '行内代码' } },
    { kind: 'link', icon: 'i-lucide-link', tooltip: { text: '链接' } }
  ],
  [
    { kind: 'heading', level: 2, icon: 'i-lucide-heading-2', tooltip: { text: '二级标题' } },
    { kind: 'heading', level: 3, icon: 'i-lucide-heading-3', tooltip: { text: '三级标题' } },
    { kind: 'bulletList', icon: 'i-lucide-list', tooltip: { text: '无序列表' } },
    { kind: 'orderedList', icon: 'i-lucide-list-ordered', tooltip: { text: '有序列表' } },
    { kind: 'taskList', icon: 'i-lucide-list-checks', tooltip: { text: '待办列表' } }
  ]
]
