<script setup lang="ts">
import {
  formatAttachmentMarkdown,
  insertMarkdownAtCursor,
  isProtectedAttachmentUrl,
  isSafeMarkdownUrl
} from '~/utils/attachments'
import { extractApiErrorMessage, AtlasApiError } from '~/utils/authClient'
import { readMarkdownEditorMode, writeMarkdownEditorMode } from '~/utils/pagePersistence'

const props = defineProps<{
  modelValue: string
  placeholder?: string
  readonly?: boolean
  projectId?: string
  taskId?: string
  defaultMode?: 'live' | 'split' | 'source'
  startEditing?: boolean
  minRows?: number
  borderless?: boolean
}>()

const emit = defineEmits<{
  'update:modelValue': [value: string]
  save: [value: string]
  navigateTask: [idOrKey: string]
  submitShortcut: []
}>()

const config = useRuntimeConfig()
const api = useAtlasApi()

const mode = ref<'live' | 'split' | 'source'>(props.defaultMode ?? 'live')
onMounted(() => {
  const savedMode = readMarkdownEditorMode()
  if (savedMode) {
    mode.value = savedMode
  }
})
watch(mode, (val) => {
  writeMarkdownEditorMode(val)
})
const editingInline = ref(Boolean(props.startEditing && !props.readonly))
const textareaRef = ref<HTMLTextAreaElement | null>(null)
const fileInputRef = ref<HTMLInputElement | null>(null)
const uploading = ref(false)
const uploadError = ref<string | null>(null)

// 缓存受保护附件的 blob: URL，避免重复请求，并在卸载时统一回收
const blobUrlMap = reactive<Record<string, string>>({})
const pendingBlobLoads = new Set<string>()

const draft = computed({
  get: () => props.modelValue,
  set: (v: string) => emit('update:modelValue', v)
})

interface InlineSegment {
  kind: 'text' | 'bold' | 'code' | 'taskRef' | 'image' | 'link'
  text: string
  refKey?: string
  url?: string
}

interface ParsedBlock {
  type: 'h1' | 'h2' | 'h3' | 'task' | 'bullet' | 'quote' | 'code' | 'hr' | 'p'
  lineIndex: number
  checked?: boolean
  text: string
  segments: InlineSegment[]
}

function parseInline(text: string): InlineSegment[] {
  const segments: InlineSegment[] = []
  const pattern = /(!\[([^\]]*)\]\(([^)\s]+)\)|\[([^\]]+)\]\(([^)\s]+)\)|\*\*[^*]+\*\*|`[^`]+`|(?:^|(?<=\s))(?:#\d+|[A-Z]{2,12}-\d+)(?=\b))/g
  let lastIdx = 0
  let match: RegExpExecArray | null

  while ((match = pattern.exec(text)) !== null) {
    if (match.index > lastIdx) {
      segments.push({ kind: 'text', text: text.slice(lastIdx, match.index) })
    }
    const token = match[0]
    if (match[2] !== undefined && match[3] !== undefined) {
      if (isSafeMarkdownUrl(match[3])) {
        segments.push({ kind: 'image', text: match[2], url: match[3] })
      } else {
        segments.push({ kind: 'text', text: token })
      }
    } else if (match[4] !== undefined && match[5] !== undefined) {
      if (isSafeMarkdownUrl(match[5])) {
        segments.push({ kind: 'link', text: match[4], url: match[5] })
      } else {
        segments.push({ kind: 'text', text: token })
      }
    } else if (token.startsWith('**') && token.endsWith('**')) {
      segments.push({ kind: 'bold', text: token.slice(2, -2) })
    } else if (token.startsWith('`') && token.endsWith('`')) {
      segments.push({ kind: 'code', text: token.slice(1, -1) })
    } else {
      segments.push({ kind: 'taskRef', text: token, refKey: token })
    }
    lastIdx = match.index + token.length
  }

  if (lastIdx < text.length) {
    segments.push({ kind: 'text', text: text.slice(lastIdx) })
  }

  return segments
}

const blocks = computed<ParsedBlock[]>(() => {
  const lines = (props.modelValue || '').split('\n')
  const result: ParsedBlock[] = []
  let inCode = false
  let codeLines: string[] = []
  let codeStart = 0

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i] ?? ''
    if (line.trim().startsWith('```')) {
      if (!inCode) {
        inCode = true
        codeStart = i
        codeLines = []
      } else {
        inCode = false
        result.push({
          type: 'code',
          lineIndex: codeStart,
          text: codeLines.join('\n'),
          segments: []
        })
      }
      continue
    }

    if (inCode) {
      codeLines.push(line)
      continue
    }

    if (/^---+$/.test(line.trim())) {
      result.push({ type: 'hr', lineIndex: i, text: '', segments: [] })
    } else if (line.startsWith('### ')) {
      const text = line.slice(4)
      result.push({ type: 'h3', lineIndex: i, text, segments: parseInline(text) })
    } else if (line.startsWith('## ')) {
      const text = line.slice(3)
      result.push({ type: 'h2', lineIndex: i, text, segments: parseInline(text) })
    } else if (line.startsWith('# ')) {
      const text = line.slice(2)
      result.push({ type: 'h1', lineIndex: i, text, segments: parseInline(text) })
    } else if (/^- \[( |x|X)\] /.test(line)) {
      const checked = line[3]?.toLowerCase() === 'x'
      const text = line.slice(6)
      result.push({ type: 'task', lineIndex: i, checked, text, segments: parseInline(text) })
    } else if (line.startsWith('- ') || line.startsWith('* ')) {
      const text = line.slice(2)
      result.push({ type: 'bullet', lineIndex: i, text, segments: parseInline(text) })
    } else if (line.startsWith('> ')) {
      const text = line.slice(2)
      result.push({ type: 'quote', lineIndex: i, text, segments: parseInline(text) })
    } else {
      result.push({ type: 'p', lineIndex: i, text: line, segments: parseInline(line) })
    }
  }

  if (inCode && codeLines.length > 0) {
    result.push({ type: 'code', lineIndex: codeStart, text: codeLines.join('\n'), segments: [] })
  }

  return result
})

function resolveImageSrc(rawUrl: string): string {
  if (isProtectedAttachmentUrl(rawUrl, config.public.apiBaseUrl)) {
    return blobUrlMap[rawUrl] ?? ''
  }
  return rawUrl
}

function ensureProtectedImageLoaded(rawUrl: string) {
  if (!import.meta.client) return
  if (!isProtectedAttachmentUrl(rawUrl, config.public.apiBaseUrl)) return
  if (blobUrlMap[rawUrl] || pendingBlobLoads.has(rawUrl)) return

  pendingBlobLoads.add(rawUrl)
  void api.fetchAttachmentBlobUrl(rawUrl)
    .then((objectUrl) => {
      blobUrlMap[rawUrl] = objectUrl
    })
    .catch(() => {
      // 鉴权失败或文件缺失时保持占位，避免未捕获异常
    })
    .finally(() => {
      pendingBlobLoads.delete(rawUrl)
    })
}

watch(
  blocks,
  (list) => {
    for (const block of list) {
      for (const seg of block.segments) {
        if (seg.kind === 'image' && seg.url) {
          ensureProtectedImageLoaded(seg.url)
        }
      }
    }
  },
  { immediate: true }
)

onBeforeUnmount(() => {
  for (const objectUrl of Object.values(blobUrlMap)) {
    URL.revokeObjectURL(objectUrl)
  }
})

function toggleChecklistLine(lineIndex: number) {
  if (props.readonly) return
  const lines = (props.modelValue || '').split('\n')
  const line = lines[lineIndex]
  if (!line) return
  if (line.startsWith('- [ ] ')) {
    lines[lineIndex] = `- [x] ${line.slice(6)}`
  } else if (/^- \[[xX]\] /.test(line)) {
    lines[lineIndex] = `- [ ] ${line.slice(6)}`
  }
  const next = lines.join('\n')
  emit('update:modelValue', next)
  emit('save', next)
}

function enterEdit() {
  if (props.readonly) return
  editingInline.value = true
  nextTick(() => {
    textareaRef.value?.focus()
  })
}

function handleBlur() {
  editingInline.value = false
  emit('save', props.modelValue)
}

function triggerFilePicker() {
  if (props.readonly || uploading.value) return
  fileInputRef.value?.click()
}

async function uploadAndInsert(file: File) {
  if (props.readonly || uploading.value) return
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    uploadError.value = '需联网操作：离线状态下不支持上传附件图片。'
    return
  }
  uploading.value = true
  uploadError.value = null
  try {
    const uploaded = await api.uploadAttachment(file, {
      projectId: props.projectId,
      taskId: props.taskId
    })
    const fullUrl = api.authClient.resolveUrl(uploaded.url)
    const snippet = formatAttachmentMarkdown(uploaded.fileName, fullUrl, uploaded.isImage)
    const el = textareaRef.value
    const { value, cursor } = insertMarkdownAtCursor(
      props.modelValue || '',
      snippet,
      el?.selectionStart ?? null,
      el?.selectionEnd ?? null
    )
    emit('update:modelValue', value)
    emit('save', value)
    if (uploaded.isImage) {
      ensureProtectedImageLoaded(fullUrl)
    }
    await nextTick()
    if (textareaRef.value) {
      textareaRef.value.focus()
      textareaRef.value.setSelectionRange(cursor, cursor)
    }
  } catch (err) {
    if (err instanceof AtlasApiError) {
      uploadError.value = extractApiErrorMessage(err.body, err.message)
    } else if (err instanceof Error) {
      uploadError.value = err.message
    } else {
      uploadError.value = '上传附件失败，请稍后重试。'
    }
  } finally {
    uploading.value = false
  }
}

async function handleFileSelected(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  await uploadAndInsert(file)
}

async function handlePaste(event: ClipboardEvent) {
  if (props.readonly) return
  const items = event.clipboardData?.items
  if (!items) return

  for (const item of items) {
    if (item.kind === 'file' && item.type.startsWith('image/')) {
      const file = item.getAsFile()
      if (file) {
        event.preventDefault()
        await uploadAndInsert(file)
        return
      }
    }
  }
}

async function openProtectedLink(url: string) {
  if (!isProtectedAttachmentUrl(url, config.public.apiBaseUrl)) {
    window.open(url, '_blank', 'noopener,noreferrer')
    return
  }
  try {
    const objectUrl = blobUrlMap[url] ?? await api.fetchAttachmentBlobUrl(url)
    blobUrlMap[url] = objectUrl
    window.open(objectUrl, '_blank', 'noopener,noreferrer')
  } catch {
    uploadError.value = '无法打开附件，请确认已登录且具有访问权限。'
  }
}
</script>

<template>
  <div
    class="bg-default overflow-hidden"
    :class="borderless ? 'rounded-none border-0' : 'rounded-lg border border-default/70'"
  >
    <div
      class="flex items-center justify-between gap-2 py-1.5"
      :class="borderless ? 'border-b border-default/50 bg-transparent px-1' : 'border-b border-default/70 bg-elevated/30 px-3'"
    >
      <div class="flex items-center gap-1.5 text-xs text-muted min-w-0">
        <UIcon name="i-lucide-file-text" class="size-3.5 shrink-0" />
        <span class="truncate">Markdown<span class="hidden sm:inline"> 笔记（支持粘贴图片、`#42` / `KEY-1` 跳转）</span></span>
      </div>
      <div class="flex items-center gap-1 shrink-0">
        <template v-if="!readonly">
          <input
            ref="fileInputRef"
            type="file"
            class="hidden"
            accept="image/png,image/jpeg,image/webp,image/gif,application/pdf,application/zip,text/plain,text/markdown,application/json"
            @change="handleFileSelected"
          >
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-paperclip"
            :loading="uploading"
            :label="uploading ? '上传中' : '上传'"
            @click="triggerFilePicker"
          />
        </template>
        <UButton
          size="xs"
          :color="mode === 'live' ? 'primary' : 'neutral'"
          :variant="mode === 'live' ? 'soft' : 'ghost'"
          label="即时渲染"
          @click="mode = 'live'; editingInline = false"
        />
        <UButton
          size="xs"
          class="hidden sm:inline-flex"
          :color="mode === 'split' ? 'primary' : 'neutral'"
          :variant="mode === 'split' ? 'soft' : 'ghost'"
          label="分栏"
          @click="mode = 'split'"
        />
        <UButton
          size="xs"
          :color="mode === 'source' ? 'primary' : 'neutral'"
          :variant="mode === 'source' ? 'soft' : 'ghost'"
          label="源码"
          @click="mode = 'source'"
        />
      </div>
    </div>

    <div
      v-if="uploadError"
      class="flex items-center justify-between gap-2 border-b border-error/30 bg-error/10 px-3 py-1.5 text-xs text-error"
    >
      <span>{{ uploadError }}</span>
      <button type="button" class="hover:underline" @click="uploadError = null">
        关闭
      </button>
    </div>

    <div
      class="grid"
      :class="mode === 'split' ? 'grid-cols-1 md:grid-cols-2 divide-y md:divide-y-0 md:divide-x divide-default' : 'grid-cols-1'"
    >
      <div v-if="mode === 'source' || mode === 'split' || (mode === 'live' && editingInline)" class="p-4">
        <textarea
          ref="textareaRef"
          v-model="draft"
          :rows="minRows ?? 7"
          :readonly="readonly"
          :placeholder="placeholder || '支持 Markdown：**加粗**、`代码`、粘贴图片、- [ ] 待办项、#42 任务引用...'"
          class="w-full resize-y bg-transparent font-mono text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none"
          @blur="mode === 'live' ? handleBlur() : emit('save', draft)"
          @paste="handlePaste"
          @keydown.meta.s.prevent="emit('save', draft)"
          @keydown.ctrl.s.prevent="emit('save', draft)"
          @keydown.meta.enter.prevent="emit('submitShortcut')"
          @keydown.ctrl.enter.prevent="emit('submitShortcut')"
        />
      </div>

      <div
        v-if="mode === 'split' || (mode === 'live' && !editingInline)"
        class="min-h-32 p-4 text-sm leading-relaxed space-y-2 cursor-text"
        @click="mode === 'live' ? enterEdit() : undefined"
      >
        <div v-if="!modelValue?.trim()" class="text-sm text-muted">
          点击编辑描述（支持粘贴图片、`- [ ]` 交互复选框与 `#数字` 任务跳转）
        </div>
        <template v-else>
          <template v-for="(block, idx) in blocks" :key="idx">
            <hr v-if="block.type === 'hr'" class="border-default my-2">
            <pre
              v-else-if="block.type === 'code'"
              class="rounded bg-elevated px-2.5 py-2 font-mono text-xs text-default overflow-x-auto"
            ><code>{{ block.text }}</code></pre>
            <h1 v-else-if="block.type === 'h1'" class="text-base font-semibold text-default pt-1">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <a
                  v-else-if="seg.kind === 'link'"
                  :href="seg.url"
                  class="text-primary hover:underline"
                  @click.stop.prevent="openProtectedLink(seg.url!)"
                >{{ seg.text }}</a>
                <img
                  v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
                  :src="resolveImageSrc(seg.url!)"
                  :alt="seg.text"
                  class="my-2 max-h-80 rounded border border-default/60 object-contain"
                  @click.stop
                >
                <span v-else-if="seg.kind === 'image'" class="text-xs text-muted">[图片: {{ seg.text || 'image' }}]</span>
                <span v-else>{{ seg.text }}</span>
              </template>
            </h1>
            <h2 v-else-if="block.type === 'h2'" class="text-sm font-semibold text-default pt-1">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <a
                  v-else-if="seg.kind === 'link'"
                  :href="seg.url"
                  class="text-primary hover:underline"
                  @click.stop.prevent="openProtectedLink(seg.url!)"
                >{{ seg.text }}</a>
                <img
                  v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
                  :src="resolveImageSrc(seg.url!)"
                  :alt="seg.text"
                  class="my-2 max-h-80 rounded border border-default/60 object-contain"
                  @click.stop
                >
                <span v-else-if="seg.kind === 'image'" class="text-xs text-muted">[图片: {{ seg.text || 'image' }}]</span>
                <span v-else>{{ seg.text }}</span>
              </template>
            </h2>
            <h3 v-else-if="block.type === 'h3'" class="text-xs font-semibold uppercase tracking-wide text-muted pt-1">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'" class="text-default">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs normal-case tracking-normal">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs normal-case tracking-normal text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <a
                  v-else-if="seg.kind === 'link'"
                  :href="seg.url"
                  class="normal-case tracking-normal text-primary hover:underline"
                  @click.stop.prevent="openProtectedLink(seg.url!)"
                >{{ seg.text }}</a>
                <img
                  v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
                  :src="resolveImageSrc(seg.url!)"
                  :alt="seg.text"
                  class="my-2 max-h-80 rounded border border-default/60 object-contain"
                  @click.stop
                >
                <span v-else-if="seg.kind === 'image'" class="normal-case tracking-normal text-xs text-muted">[图片: {{ seg.text || 'image' }}]</span>
                <span v-else>{{ seg.text }}</span>
              </template>
            </h3>
            <div v-else-if="block.type === 'task'" class="flex items-start gap-1.5">
              <button
                type="button"
                :aria-label="block.checked ? '取消勾选待办项' : '勾选待办项'"
                :aria-pressed="block.checked"
                class="-m-1.5 mr-0 flex shrink-0 items-center justify-center p-2 cursor-pointer"
                @click.stop="toggleChecklistLine(block.lineIndex)"
              >
                <span
                  class="flex size-4 items-center justify-center rounded border transition-colors"
                  :class="block.checked ? 'border-success bg-success/15 text-success' : 'border-muted hover:border-primary'"
                >
                  <UIcon v-if="block.checked" name="i-lucide-check" class="size-3" />
                </span>
              </button>
              <span class="pt-0.5" :class="{ 'line-through text-muted': block.checked }">
                <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                  <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                  <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                  <button
                    v-else-if="seg.kind === 'taskRef'"
                    type="button"
                    class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                    @click.stop="emit('navigateTask', seg.refKey!)"
                  >
                    {{ seg.text }}
                  </button>
                  <a
                    v-else-if="seg.kind === 'link'"
                    :href="seg.url"
                    class="text-primary hover:underline"
                    @click.stop.prevent="openProtectedLink(seg.url!)"
                  >{{ seg.text }}</a>
                  <img
                    v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
                    :src="resolveImageSrc(seg.url!)"
                    :alt="seg.text"
                    class="my-2 max-h-80 rounded border border-default/60 object-contain"
                    @click.stop
                  >
                  <span v-else-if="seg.kind === 'image'" class="text-xs text-muted">[图片: {{ seg.text || 'image' }}]</span>
                  <span v-else>{{ seg.text }}</span>
                </template>
              </span>
            </div>
            <div v-else-if="block.type === 'bullet'" class="flex items-start gap-2 pl-1">
              <span class="mt-2 size-1.5 shrink-0 rounded-full bg-muted" />
              <span>
                <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                  <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                  <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                  <button
                    v-else-if="seg.kind === 'taskRef'"
                    type="button"
                    class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                    @click.stop="emit('navigateTask', seg.refKey!)"
                  >
                    {{ seg.text }}
                  </button>
                  <a
                    v-else-if="seg.kind === 'link'"
                    :href="seg.url"
                    class="text-primary hover:underline"
                    @click.stop.prevent="openProtectedLink(seg.url!)"
                  >{{ seg.text }}</a>
                  <img
                    v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
                    :src="resolveImageSrc(seg.url!)"
                    :alt="seg.text"
                    class="my-2 max-h-80 rounded border border-default/60 object-contain"
                    @click.stop
                  >
                  <span v-else-if="seg.kind === 'image'" class="text-xs text-muted">[图片: {{ seg.text || 'image' }}]</span>
                  <span v-else>{{ seg.text }}</span>
                </template>
              </span>
            </div>
            <blockquote v-else-if="block.type === 'quote'" class="border-l-2 border-primary/50 pl-3 text-muted italic">
              {{ block.text }}
            </blockquote>
            <p v-else-if="block.text" class="text-default">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <a
                  v-else-if="seg.kind === 'link'"
                  :href="seg.url"
                  class="text-primary hover:underline"
                  @click.stop.prevent="openProtectedLink(seg.url!)"
                >{{ seg.text }}</a>
                <img
                  v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
                  :src="resolveImageSrc(seg.url!)"
                  :alt="seg.text"
                  class="my-2 max-h-80 rounded border border-default/60 object-contain"
                  @click.stop
                >
                <span v-else-if="seg.kind === 'image'" class="text-xs text-muted">[图片: {{ seg.text || 'image' }}]</span>
                <span v-else>{{ seg.text }}</span>
              </template>
            </p>
            <div v-else class="h-1.5" />
          </template>
        </template>
      </div>
    </div>
  </div>
</template>
