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
  variant?: 'default' | 'document' | 'compact'
  disabled?: boolean
  uploadDisabled?: boolean
  submitOnModEnter?: boolean
  autoGrow?: boolean
  previewPlaceholder?: string
}>(), {
  variant: 'default',
  disabled: false,
  uploadDisabled: false,
  submitOnModEnter: false,
  autoGrow: false
})

const emit = defineEmits<{
  'update:modelValue': [value: string]
  save: [value: string]
  navigateTask: [idOrKey: string]
  submitShortcut: []
}>()

const slots = useSlots()
const api = useAtlasApi()
const isDocument = computed(() => props.variant === 'document')
const isCompact = computed(() => props.variant === 'compact')
const isBorderless = computed(() => props.borderless || isDocument.value)
const effectiveReadonly = computed(() => props.readonly || props.disabled)
const hasDefaultFooterSlots = computed(() => Boolean(slots['actions-left'] || slots['actions-right']))

const mode = ref<'live' | 'split' | 'source'>(
  isDocument.value || isCompact.value ? 'live' : (props.defaultMode ?? 'live')
)
const compactPreview = ref(false)
const editingInline = ref(Boolean(props.startEditing && !effectiveReadonly.value))
const textareaRef = ref<HTMLTextAreaElement | null>(null)
const fileInputRef = ref<HTMLInputElement | null>(null)
const contentRef = ref<{ ensureProtectedImageLoaded: (url: string) => void } | null>(null)
const uploading = ref(false)
const pickingFile = ref(false)
const uploadError = ref<string | null>(null)

const isUploadBlocked = computed(() =>
  effectiveReadonly.value || props.uploadDisabled
)

const draft = computed({
  get: () => props.modelValue,
  set: (v: string) => emit('update:modelValue', v)
})

const supportsFieldSizing = computed(() =>
  typeof CSS !== 'undefined' && typeof CSS.supports === 'function' && CSS.supports('field-sizing', 'content')
)

function autoResizeTextarea() {
  if (!props.autoGrow && !isCompact.value) return
  if (isCompact.value && supportsFieldSizing.value) return
  const el = textareaRef.value
  if (!el) return
  el.style.height = 'auto'
  el.style.height = `${el.scrollHeight}px`
}

onMounted(() => {
  if (effectiveReadonly.value || isDocument.value || isCompact.value) {
    void nextTick(() => autoResizeTextarea())
    return
  }
  const savedMode = readMarkdownEditorMode()
  if (savedMode) {
    mode.value = savedMode
  }
  void nextTick(() => autoResizeTextarea())
})

watch(mode, (val) => {
  if (!effectiveReadonly.value && !isDocument.value && !isCompact.value) {
    writeMarkdownEditorMode(val)
  }
  void nextTick(() => autoResizeTextarea())
})

watch(compactPreview, (preview) => {
  if (!preview) {
    void nextTick(() => autoResizeTextarea())
  }
})

watch(() => props.modelValue, () => {
  void nextTick(() => autoResizeTextarea())
})

function toggleChecklistLine(lineIndex: number) {
  if (effectiveReadonly.value) return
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
  if (effectiveReadonly.value || isCompact.value) return
  editingInline.value = true
  void nextTick(() => {
    autoResizeTextarea()
    textareaRef.value?.focus()
  })
}

function handleBlur() {
  if (isCompact.value || pickingFile.value) return
  editingInline.value = false
  emit('save', props.modelValue)
}

function handleSubmitShortcut() {
  if (isDocument.value && !props.submitOnModEnter) {
    if (mode.value === 'live') {
      handleBlur()
    } else {
      emit('save', props.modelValue)
    }
    return
  }
  emit('submitShortcut')
}

function triggerFilePicker() {
  if (isUploadBlocked.value || uploading.value) return
  pickingFile.value = true
  const resetPicking = () => {
    pickingFile.value = false
    window.removeEventListener('focus', resetPicking)
  }
  window.addEventListener('focus', resetPicking, { once: true })
  fileInputRef.value?.click()
}

async function uploadAndInsert(file: File) {
  if (effectiveReadonly.value || uploading.value) return
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    uploadError.value = '需联网操作：离线状态下不支持上传附件图片。'
    return
  }
  if (props.taskId && isLocalTaskId(props.taskId)) {
    uploadError.value = '任务尚未同步到云端，暂不支持上传附件。'
    return
  }
  if (props.uploadDisabled) {
    uploadError.value = '当前状态暂不支持上传附件。'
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
    if (!isCompact.value) {
      emit('save', value)
    }
    if (uploaded.isImage) {
      contentRef.value?.ensureProtectedImageLoaded(fullUrl)
    }
    await nextTick()
    autoResizeTextarea()
    if (textareaRef.value && !(isCompact.value && compactPreview.value)) {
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
  if (effectiveReadonly.value) return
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

function resetAfterSubmit() {
  compactPreview.value = false
  uploadError.value = null
  void nextTick(() => autoResizeTextarea())
}

defineExpose({
  triggerFilePicker,
  enterEdit,
  resetAfterSubmit
})
</script>

<template>
  <!-- Compact 模式：用于评论区等常驻一体式输入场景，统一实线微圆角边框，杜绝父级 overflow-hidden 裁切渗色 -->
  <div
    v-if="isCompact"
    class="rounded-lg border border-default bg-white dark:bg-elevated/75 transition-colors focus-within:border-primary/60"
  >
    <input
      v-if="!effectiveReadonly"
      ref="fileInputRef"
      type="file"
      class="hidden"
      :accept="ATTACHMENT_ACCEPT"
      @change="handleFileSelected"
    >

    <div
      v-if="uploadError"
      class="flex items-center justify-between gap-2 rounded-t-lg border-b border-error/25 bg-error/10 px-3 py-1.5 text-xs text-error"
    >
      <span>{{ uploadError }}</span>
      <button type="button" class="hover:underline" @click="uploadError = null">
        关闭
      </button>
    </div>

    <div class="px-3.5 pt-3 pb-2">
      <textarea
        v-if="!compactPreview"
        ref="textareaRef"
        v-model="draft"
        :rows="minRows ?? 2"
        :readonly="effectiveReadonly"
        :disabled="disabled"
        :placeholder="placeholder || '发表评论… 支持 Markdown、#42 任务引用与粘贴图片'"
        class="w-full resize-none overflow-hidden bg-transparent text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none [field-sizing:content]"
        @input="autoResizeTextarea"
        @paste="handlePaste"
        @keydown.meta.enter.prevent="handleSubmitShortcut"
        @keydown.ctrl.enter.prevent="handleSubmitShortcut"
      />
      <div v-else class="min-h-12">
        <MarkdownContent
          ref="contentRef"
          :content="modelValue || ''"
          :placeholder="previewPlaceholder || '暂无可预览内容'"
          @navigate-task="emit('navigateTask', $event)"
        />
      </div>
    </div>

    <div class="flex flex-wrap items-center justify-between gap-2 px-2.5 pb-2 pt-0.5">
      <div class="flex flex-wrap items-center gap-1">
        <UButton
          v-if="!effectiveReadonly"
          size="xs"
          color="neutral"
          variant="ghost"
          :label="compactPreview ? '返回编辑' : '预览'"
          @click="compactPreview = !compactPreview"
        />
        <UButton
          v-if="!effectiveReadonly"
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-paperclip"
          :loading="uploading"
          :disabled="isUploadBlocked"
          :title="isUploadBlocked ? '需联网操作' : '上传附件'"
          aria-label="上传附件"
          @click="triggerFilePicker"
        />
        <slot name="actions-left" :preview="compactPreview" :uploading="uploading" :trigger-upload="triggerFilePicker" />
      </div>

      <div class="flex items-center gap-1">
        <slot name="actions-right" :preview="compactPreview" :uploading="uploading" :submit="() => emit('submitShortcut')" />
      </div>
    </div>
  </div>

  <!-- Document 无边框文档模式：正文预览无框，编辑态单层实线微圆角边框（绝无 ring 被裁切渗色） -->
  <div v-else-if="isDocument" class="space-y-1.5">
    <input
      v-if="!effectiveReadonly"
      ref="fileInputRef"
      type="file"
      class="hidden"
      :accept="ATTACHMENT_ACCEPT"
      @change="handleFileSelected"
    >

    <div
      v-if="uploadError"
      class="flex items-center justify-between gap-2 rounded-lg border border-error/30 bg-error/10 px-3 py-1.5 text-xs text-error"
    >
      <span>{{ uploadError }}</span>
      <button type="button" class="hover:underline" @click="uploadError = null">
        关闭
      </button>
    </div>

    <div
      v-if="!effectiveReadonly && (mode === 'source' || mode === 'split' || (mode === 'live' && editingInline))"
      class="rounded-lg border border-primary/50 bg-white dark:bg-elevated/75 p-3 space-y-2.5"
    >
      <div
        class="grid gap-3"
        :class="mode === 'split' ? 'grid-cols-1 md:grid-cols-2 md:divide-x md:divide-default/60' : 'grid-cols-1'"
      >
        <textarea
          ref="textareaRef"
          v-model="draft"
          :rows="minRows ?? 6"
          :readonly="effectiveReadonly"
          :disabled="disabled"
          :placeholder="placeholder || '输入任务描述（支持 Markdown、粘贴图片、- [ ] 待办项、#42 任务引用）...'"
          class="w-full resize-y bg-transparent font-mono text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none"
          @blur="mode === 'live' ? handleBlur() : emit('save', draft)"
          @paste="handlePaste"
          @keydown.meta.s.prevent="emit('save', draft)"
          @keydown.ctrl.s.prevent="emit('save', draft)"
          @keydown.meta.enter.prevent="handleSubmitShortcut"
          @keydown.ctrl.enter.prevent="handleSubmitShortcut"
          @keydown.esc.prevent="mode === 'live' ? handleBlur() : undefined"
        />

        <div v-if="mode === 'split'" class="min-h-24 md:pl-3">
          <MarkdownContent
            ref="contentRef"
            :content="modelValue || ''"
            :placeholder="previewPlaceholder || '暂无内容可预览'"
            interactive-checklist
            @navigate-task="emit('navigateTask', $event)"
            @toggle-checklist="toggleChecklistLine"
          />
        </div>
      </div>

      <div class="flex flex-wrap items-center justify-between gap-2 pt-0.5 text-xs">
        <div class="flex flex-wrap items-center gap-1">
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-paperclip"
            :loading="uploading"
            :disabled="isUploadBlocked"
            :title="isUploadBlocked ? '需联网操作' : '上传附件'"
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
          <slot name="actions-left" :preview="false" :uploading="uploading" :trigger-upload="triggerFilePicker" />
        </div>

        <div class="flex items-center gap-1">
          <slot name="actions-right" :preview="false" :uploading="uploading" :submit="handleBlur">
            <UButton
              size="xs"
              color="primary"
              variant="soft"
              label="完成"
              @mousedown.prevent
              @click="mode = 'live'; handleBlur()"
            />
          </slot>
        </div>
      </div>
    </div>

    <div
      v-else
      class="min-h-14 rounded-lg -mx-2.5 px-2.5 py-2 cursor-text hover:bg-muted/60 dark:hover:bg-elevated/50 transition-colors"
      @click="!effectiveReadonly && mode === 'live' ? enterEdit() : undefined"
    >
      <MarkdownContent
        ref="contentRef"
        :content="modelValue || ''"
        :placeholder="placeholder || '添加任务描述…（支持 Markdown、粘贴图片与 #42 引用）'"
        :interactive-checklist="!effectiveReadonly"
        @navigate-task="emit('navigateTask', $event)"
        @toggle-checklist="toggleChecklistLine"
      />
    </div>

    <!-- 预览态下方轻量 Slot 动作行（附件上传 + 正文定制动作如子任务/关联） -->
    <div
      v-if="!effectiveReadonly && mode === 'live' && !editingInline"
      class="flex flex-wrap items-center justify-between gap-2 pt-0.5"
    >
      <div class="flex flex-wrap items-center gap-1">
        <UButton
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-paperclip"
          label="附件"
          :loading="uploading"
          :disabled="isUploadBlocked"
          :title="isUploadBlocked ? '需联网操作' : '上传附件'"
          @click="triggerFilePicker"
        />
        <slot name="actions-left" :preview="true" :uploading="uploading" :trigger-upload="triggerFilePicker" />
      </div>
      <div class="flex items-center gap-1">
        <slot name="actions-right" :preview="true" :uploading="uploading" :submit="handleBlur" />
      </div>
    </div>
  </div>

  <!-- Default 标准模式：带顶部工具栏，支持具名插槽，兼容新建任务弹窗等既有场景 -->
  <div
    v-else
    class="overflow-hidden"
    :class="isBorderless ? 'bg-transparent rounded-none border-0' : 'bg-white dark:bg-elevated/60 rounded-lg border border-default'"
  >
    <input
      v-if="!effectiveReadonly"
      ref="fileInputRef"
      type="file"
      class="hidden"
      :accept="ATTACHMENT_ACCEPT"
      @change="handleFileSelected"
    >

    <div
      class="flex items-center justify-between gap-2 py-1.5"
      :class="isBorderless ? 'border-b border-default/50 bg-transparent px-1' : 'border-b border-default/70 bg-muted/50 dark:bg-elevated/50 px-3'"
    >
      <div class="flex items-center gap-1.5 text-xs text-muted min-w-0">
        <UIcon name="i-lucide-file-text" class="size-3.5 shrink-0" />
        <span class="truncate">Markdown<span class="hidden sm:inline"> 笔记（支持粘贴图片、`#42` / `KEY-1` 跳转）</span></span>
      </div>
      <div class="flex items-center gap-1 shrink-0">
        <UButton
          v-if="!effectiveReadonly"
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-paperclip"
          :loading="uploading"
          :disabled="isUploadBlocked"
          :title="isUploadBlocked ? '需联网操作' : '上传附件'"
          :label="uploading ? '上传中' : '上传'"
          @mousedown.prevent
          @click="triggerFilePicker"
        />
        <UButton
          size="xs"
          :color="mode === 'live' ? 'primary' : 'neutral'"
          :variant="mode === 'live' ? 'soft' : 'ghost'"
          label="即时渲染"
          @mousedown.prevent
          @click="mode = 'live'; editingInline = false"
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
    </div>

    <div
      v-if="uploadError"
      class="flex items-center justify-between gap-2 border-b border-error/25 bg-error/10 px-3 py-1.5 text-xs text-error"
    >
      <span>{{ uploadError }}</span>
      <button type="button" class="hover:underline" @click="uploadError = null">
        关闭
      </button>
    </div>

    <div
      class="grid"
      :class="!effectiveReadonly && mode === 'split' ? 'grid-cols-1 md:grid-cols-2 divide-y md:divide-y-0 md:divide-x divide-default/60' : 'grid-cols-1'"
    >
      <div
        v-if="!effectiveReadonly && (mode === 'source' || mode === 'split' || (mode === 'live' && editingInline))"
        class="p-4"
      >
        <textarea
          ref="textareaRef"
          v-model="draft"
          :rows="minRows ?? 7"
          :readonly="effectiveReadonly"
          :disabled="disabled"
          :placeholder="placeholder || '输入任务描述（支持 Markdown、粘贴图片、- [ ] 待办项、#42 任务引用）...'"
          class="w-full resize-y bg-transparent font-mono text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none"
          @blur="mode === 'live' ? handleBlur() : emit('save', draft)"
          @paste="handlePaste"
          @keydown.meta.s.prevent="emit('save', draft)"
          @keydown.ctrl.s.prevent="emit('save', draft)"
          @keydown.meta.enter.prevent="handleSubmitShortcut"
          @keydown.ctrl.enter.prevent="handleSubmitShortcut"
        />
      </div>

      <div
        v-if="effectiveReadonly || mode === 'split' || (mode === 'live' && !editingInline)"
        :class="effectiveReadonly && isBorderless ? 'p-0 min-h-0' : 'min-h-32 p-4 cursor-text'"
        @click="!effectiveReadonly && mode === 'live' ? enterEdit() : undefined"
      >
        <MarkdownContent
          ref="contentRef"
          :content="modelValue || ''"
          :placeholder="placeholder || '添加任务描述…（支持 Markdown、粘贴图片与 #42 引用）'"
          :interactive-checklist="!effectiveReadonly"
          @navigate-task="emit('navigateTask', $event)"
          @toggle-checklist="toggleChecklistLine"
        />
      </div>
    </div>

    <div
      v-if="hasDefaultFooterSlots"
      class="flex flex-wrap items-center justify-between gap-2 border-t border-default/60 px-3 py-2"
    >
      <div class="flex flex-wrap items-center gap-1">
        <slot name="actions-left" :preview="mode === 'live' && !editingInline" :uploading="uploading" :trigger-upload="triggerFilePicker" />
      </div>
      <div class="flex items-center gap-1">
        <slot name="actions-right" :preview="mode === 'live' && !editingInline" :uploading="uploading" :submit="() => emit('submitShortcut')" />
      </div>
    </div>
  </div>
</template>
