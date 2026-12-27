<script setup lang="ts">
import {
  ATTACHMENT_ACCEPT,
  formatAttachmentMarkdown,
  insertMarkdownAtCursor
} from '~/utils/attachments'
import { extractApiErrorMessage, AtlasApiError } from '~/utils/authClient'
import { isLocalTaskId } from '~/utils/offlineOutbox'
import { readMarkdownEditorMode, writeMarkdownEditorMode } from '~/utils/pagePersistence'

const props = withDefaults(defineProps<{
  modelValue: string
  placeholder?: string
  readonly?: boolean
  projectId?: string
  taskId?: string
  defaultMode?: 'live' | 'split' | 'source'
  startEditing?: boolean
  minRows?: number
  borderless?: boolean
  variant?: 'default' | 'document'
}>(), {
  variant: 'default'
})

const emit = defineEmits<{
  'update:modelValue': [value: string]
  save: [value: string]
  navigateTask: [idOrKey: string]
  submitShortcut: []
}>()

const api = useAtlasApi()
const isDocument = computed(() => props.variant === 'document')
const isBorderless = computed(() => props.borderless || isDocument.value)

const mode = ref<'live' | 'split' | 'source'>(isDocument.value ? 'live' : (props.defaultMode ?? 'live'))
onMounted(() => {
  if (props.readonly || isDocument.value) return
  const savedMode = readMarkdownEditorMode()
  if (savedMode) {
    mode.value = savedMode
  }
})
watch(mode, (val) => {
  if (props.readonly || isDocument.value) return
  writeMarkdownEditorMode(val)
})

const editingInline = ref(Boolean(props.startEditing && !props.readonly))
const textareaRef = ref<HTMLTextAreaElement | null>(null)
const fileInputRef = ref<HTMLInputElement | null>(null)
const contentRef = ref<{ ensureProtectedImageLoaded: (url: string) => void } | null>(null)
const uploading = ref(false)
const pickingFile = ref(false)
const uploadError = ref<string | null>(null)

const draft = computed({
  get: () => props.modelValue,
  set: (v: string) => emit('update:modelValue', v)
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
  if (pickingFile.value) return
  editingInline.value = false
  emit('save', props.modelValue)
}

function handleSubmitShortcut() {
  if (isDocument.value && mode.value === 'live') {
    handleBlur()
    return
  }
  emit('submitShortcut')
}

function triggerFilePicker() {
  if (props.readonly || uploading.value) return
  pickingFile.value = true
  const resetPicking = () => {
    pickingFile.value = false
    window.removeEventListener('focus', resetPicking)
  }
  window.addEventListener('focus', resetPicking, { once: true })
  fileInputRef.value?.click()
}

async function uploadAndInsert(file: File) {
  if (props.readonly || uploading.value) return
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    uploadError.value = '需联网操作：离线状态下不支持上传附件图片。'
    return
  }
  if (props.taskId && isLocalTaskId(props.taskId)) {
    uploadError.value = '任务尚未同步到云端，暂不支持上传附件。'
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
      contentRef.value?.ensureProtectedImageLoaded(fullUrl)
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
    pickingFile.value = false
  }
}

async function handleFileSelected(event: Event) {
  pickingFile.value = false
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

defineExpose({
  triggerFilePicker,
  enterEdit
})
</script>

<template>
  <div
    class="overflow-hidden"
    :class="isBorderless ? 'bg-transparent rounded-none border-0' : 'bg-default rounded-lg border border-default/70'"
  >
    <input
      v-if="!readonly"
      ref="fileInputRef"
      type="file"
      class="hidden"
      :accept="ATTACHMENT_ACCEPT"
      @change="handleFileSelected"
    >

    <!-- 标准模式展示顶部工具栏；document 无边框文档模式彻底隐藏顶部常驻栏 -->
    <div
      v-if="!isDocument"
      class="flex items-center justify-between gap-2 py-1.5"
      :class="isBorderless ? 'border-b border-default/50 bg-transparent px-1' : 'border-b border-default/70 bg-elevated/30 px-3'"
    >
      <div class="flex items-center gap-1.5 text-xs text-muted min-w-0">
        <UIcon name="i-lucide-file-text" class="size-3.5 shrink-0" />
        <span class="truncate">Markdown<span class="hidden sm:inline"> 笔记（支持粘贴图片、`#42` / `KEY-1` 跳转）</span></span>
      </div>
      <div class="flex items-center gap-1 shrink-0">
        <UButton
          v-if="!readonly"
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-paperclip"
          :loading="uploading"
          :label="uploading ? '上传中' : '上传'"
          @click="triggerFilePicker"
        />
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
      class="flex items-center justify-between gap-2 rounded-lg bg-error/10 px-3 py-1.5 text-xs text-error mb-2"
    >
      <span>{{ uploadError }}</span>
      <button type="button" class="hover:underline" @click="uploadError = null">
        关闭
      </button>
    </div>

    <div
      class="grid"
      :class="!readonly && mode === 'split' ? 'grid-cols-1 md:grid-cols-2 divide-y md:divide-y-0 md:divide-x divide-default/60' : 'grid-cols-1'"
    >
      <div
        v-if="!readonly && (mode === 'source' || mode === 'split' || (mode === 'live' && editingInline))"
        :class="isDocument ? 'rounded-xl bg-elevated/35 p-3 ring-1 ring-primary/35 space-y-2' : 'p-4'"
      >
        <textarea
          ref="textareaRef"
          v-model="draft"
          :rows="minRows ?? (isDocument ? 6 : 7)"
          :readonly="readonly"
          :placeholder="placeholder || '输入任务描述（支持 Markdown、粘贴图片、- [ ] 待办项、#42 任务引用）...'"
          class="w-full resize-y bg-transparent font-mono text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none"
          @blur="mode === 'live' ? handleBlur() : emit('save', draft)"
          @paste="handlePaste"
          @keydown.meta.s.prevent="emit('save', draft)"
          @keydown.ctrl.s.prevent="emit('save', draft)"
          @keydown.meta.enter.prevent="handleSubmitShortcut"
          @keydown.ctrl.enter.prevent="handleSubmitShortcut"
          @keydown.esc.prevent="isDocument && mode === 'live' ? handleBlur() : undefined"
        />

        <!-- document 无边框文档模式编辑态极简底栏 -->
        <div v-if="isDocument" class="flex flex-wrap items-center justify-between gap-2 pt-1 text-xs">
          <div class="flex items-center gap-1">
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-paperclip"
              :loading="uploading"
              :label="uploading ? '上传中' : '插入图片'"
              @mousedown.prevent
              @click="triggerFilePicker"
            />
            <UButton
              size="xs"
              :color="mode === 'live' ? 'primary' : 'neutral'"
              :variant="mode === 'live' ? 'soft' : 'ghost'"
              label="即时"
              @mousedown.prevent
              @click="mode = 'live'"
            />
            <UButton
              size="xs"
              class="hidden sm:inline-flex"
              :color="mode === 'split' ? 'primary' : 'neutral'"
              :variant="mode === 'split' ? 'soft' : 'ghost'"
              label="分栏"
              @mousedown.prevent
              @click="mode = 'split'"
            />
            <UButton
              size="xs"
              :color="mode === 'source' ? 'primary' : 'neutral'"
              :variant="mode === 'source' ? 'soft' : 'ghost'"
              label="源码"
              @mousedown.prevent
              @click="mode = 'source'"
            />
          </div>
          <UButton
            size="xs"
            color="primary"
            variant="soft"
            label="完成"
            @mousedown.prevent
            @click="mode = 'live'; handleBlur()"
          />
        </div>
      </div>

      <div
        v-if="readonly || mode === 'split' || (mode === 'live' && !editingInline)"
        :class="[
          readonly && isBorderless
            ? 'p-0 min-h-0'
            : isDocument
              ? 'min-h-14 rounded-xl -mx-2.5 px-2.5 py-2 cursor-text hover:bg-elevated/35 transition-colors'
              : 'min-h-32 p-4 cursor-text'
        ]"
        @click="!readonly && mode === 'live' ? enterEdit() : undefined"
      >
        <MarkdownContent
          ref="contentRef"
          :content="modelValue || ''"
          :placeholder="placeholder || '添加任务描述…（支持 Markdown、粘贴图片与 #42 引用）'"
          :interactive-checklist="!readonly"
          @navigate-task="emit('navigateTask', $event)"
          @toggle-checklist="toggleChecklistLine"
        />
      </div>
    </div>
  </div>
</template>
