<script setup lang="ts">
import type { Editor } from '@tiptap/core'
import TaskItem from '@tiptap/extension-task-item'
import TaskList from '@tiptap/extension-task-list'
import {
  BUBBLE_TOOLBAR_ITEMS,
  createProtectedImageExtension,
  createTaskReferenceExtension,
  evaluateEditorMarkdownUpdate,
  extractImageFilesFromDataTransfer,
  resolveFlushedEditorMarkdown,
  shouldSyncExternalMarkdown
} from '~/utils/editorExtensions'
import { isLocalTaskId } from '~/utils/offlineOutbox'
import { createTaskAutocompleteExtension } from '~/utils/taskAutocompleteExtension'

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
  resetSeq?: number
}>(), {
  variant: 'default',
  disabled: false,
  uploadDisabled: false,
  submitOnModEnter: false,
  autoGrow: false,
  resetSeq: 0
})

const emit = defineEmits<{
  'update:modelValue': [value: string]
  save: [value: string]
  navigateTask: [idOrKey: string]
  submitShortcut: []
}>()

const slots = useSlots()
const config = useRuntimeConfig()
const api = useAtlasApi()
const preview = useAttachmentPreview()

const isDocument = computed(() => props.variant === 'document')
const isCompact = computed(() => props.variant === 'compact')
const isBorderless = computed(() => props.borderless || isDocument.value)
const effectiveReadonly = computed(() => props.readonly || props.disabled)
const hasDefaultFooterSlots = computed(() => Boolean(slots['actions-left'] || slots['actions-right']))
const hasRightSlot = computed(() => Boolean(slots['actions-right']))

const sourceMode = ref(props.defaultMode === 'source' && !effectiveReadonly.value)
const isEditorFocused = ref(false)
const hasUserEdited = ref(false)
const baselineSerializedMarkdown = ref<string | null>(null)
const baselineRawMarkdown = ref(props.modelValue || '')
const localMarkdown = ref(props.modelValue || '')

function resetEditBaseline(nextRaw: string) {
  hasUserEdited.value = false
  baselineSerializedMarkdown.value = null
  baselineRawMarkdown.value = nextRaw
}
const uEditorRef = shallowRef<{ editor?: Editor | null } | null>(null)
const sourceTextareaRef = ref<{ el: HTMLTextAreaElement | null } | null>(null)
const textareaRef = computed(() => sourceTextareaRef.value?.el ?? null)
const uploadActionsRef = ref<{ triggerFilePicker: () => void; triggerImagePicker: () => void } | null>(null)
const refPopoverRef = ref<{ handleKeyDown: (event: KeyboardEvent) => boolean } | null>(null)

const isUploadBlocked = computed(() =>
  effectiveReadonly.value || props.uploadDisabled
)

const {
  effectivePlaceholder,
  editorMinHeightClass,
  autoResizeTextarea
} = useMarkdownEditorLayout({
  placeholder: () => props.placeholder,
  minRows: () => props.minRows,
  isCompact,
  isDocument,
  sourceMode,
  textareaRef
})

const {
  autocompleteState,
  closeAutocomplete,
  updateAutocompleteState,
  handleAutocompleteSelect
} = useMarkdownEditorAutocomplete({
  getEditor: () => uEditorRef.value?.editor ?? null,
  onMarkdownChanged: (nextMd) => {
    if (nextMd !== localMarkdown.value) {
      hasUserEdited.value = true
      localMarkdown.value = nextMd
      emit('update:modelValue', nextMd)
    }
  }
})

function validateUploadAllowed(): string | null {
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    return '需联网操作：离线状态下不支持上传附件图片。'
  }
  if (props.taskId && isLocalTaskId(props.taskId)) {
    return '任务尚未同步到云端，暂不支持上传附件。'
  }
  if (props.uploadDisabled) {
    return '当前状态暂不支持上传附件。'
  }
  return null
}

const {
  uploading,
  pickingFile,
  uploadError,
  triggerFilePicker,
  uploadFiles,
  handleSourcePaste,
  handleSourceDrop
} = useMarkdownEditorUpload({
  projectId: () => props.projectId,
  taskId: () => props.taskId,
  effectiveReadonly,
  isUploadBlocked,
  isCompact,
  sourceMode,
  getEditor: () => uEditorRef.value?.editor ?? null,
  textareaRef,
  uploadActionsRef,
  validateUploadAllowed,
  onMarkdownInserted: (nextMd, shouldSave) => {
    hasUserEdited.value = true
    localMarkdown.value = nextMd
    emit('update:modelValue', nextMd)
    if (shouldSave) {
      emit('save', nextMd)
    }
  },
  autoResizeTextarea
})

const customExtensions = [
  TaskList,
  TaskItem.configure({ nested: true }),
  createProtectedImageExtension({
    apiBaseUrl: config.public.apiBaseUrl,
    fetchBlobUrl: (url: string) => api.fetchAttachmentBlobUrl(url),
    onPreviewImage: ({ url, alt, allImages }) => {
      const targets = allImages.map(item => ({
        url: item.url,
        fileName: item.alt || '图片',
        isImage: true
      }))
      const idx = targets.findIndex(item => item.url === url)
      if (idx >= 0) {
        preview.openImageLightbox(targets, idx)
      } else {
        preview.openImageLightbox([{ url, fileName: alt || '图片', isImage: true }], 0)
      }
    }
  }),
  createTaskReferenceExtension({
    onNavigate: (key: string) => emit('navigateTask', key)
  }),
  createTaskAutocompleteExtension({
    onStateChange: updateAutocompleteState,
    onKeyDown: (event) => refPopoverRef.value?.handleKeyDown(event) ?? false
  })
]

// 切换任务或服务端冲突强制重置时清空错误态、关闭源码模式并强制同步文档
watch(
  [() => props.taskId, () => props.resetSeq],
  ([nextId, nextSeq], [prevId, prevSeq]) => {
    if (nextId === prevId && nextSeq === prevSeq) return
    uploadError.value = null
    closeAutocomplete()
    sourceMode.value = false
    isEditorFocused.value = false
    const initialRaw = props.modelValue || ''
    resetEditBaseline(initialRaw)
    localMarkdown.value = initialRaw
  }
)

// SWR 后台刷新防冲刷：外部 modelValue 变更时仅在内容不同且未聚焦编辑时同步
watch(
  () => props.modelValue,
  (nextVal) => {
    const normalized = nextVal || ''
    if (shouldSyncExternalMarkdown({
      externalValue: normalized,
      localValue: localMarkdown.value,
      isFocused: isEditorFocused.value
    })) {
      resetEditBaseline(normalized)
      localMarkdown.value = normalized
    }
    if (sourceMode.value) {
      void nextTick(() => autoResizeTextarea())
    }
  }
)

watch(sourceMode, (isSource) => {
  closeAutocomplete()
  if (isSource) {
    void nextTick(() => {
      autoResizeTextarea()
      textareaRef.value?.focus()
    })
  } else {
    void nextTick(() => {
      uEditorRef.value?.editor?.commands.focus('end')
    })
  }
})

function handleEditorUpdate(val: unknown) {
  const next = typeof val === 'string' ? val : ''
  const result = evaluateEditorMarkdownUpdate({
    nextMarkdown: next,
    rawModelValue: baselineRawMarkdown.value,
    localMarkdown: localMarkdown.value,
    baselineSerialized: baselineSerializedMarkdown.value,
    isFocused: isEditorFocused.value,
    hasUserEdited: hasUserEdited.value
  })
  baselineSerializedMarkdown.value = result.nextBaselineSerialized
  hasUserEdited.value = result.nextHasUserEdited
  if (result.ignore || result.emittedValue === null) return
  localMarkdown.value = result.emittedValue
  emit('update:modelValue', result.emittedValue)
}

function handleSourceInput(event: Event) {
  const next = (event.target as HTMLTextAreaElement).value
  hasUserEdited.value = next !== baselineRawMarkdown.value
  localMarkdown.value = next
  emit('update:modelValue', next)
  autoResizeTextarea()
}

function handleFocus() {
  isEditorFocused.value = true
  if (!hasUserEdited.value && baselineSerializedMarkdown.value === null && uEditorRef.value?.editor) {
    baselineSerializedMarkdown.value = uEditorRef.value.editor.getMarkdown()
  }
}

function handleBlur() {
  isEditorFocused.value = false
  closeAutocomplete()
  if (isCompact.value || pickingFile.value || effectiveReadonly.value) return
  if (
    !hasUserEdited.value
    || localMarkdown.value === baselineRawMarkdown.value
    || (baselineSerializedMarkdown.value !== null && localMarkdown.value === baselineSerializedMarkdown.value)
  ) {
    return
  }
  emit('save', localMarkdown.value)
}

function handleContainerClick(event: MouseEvent) {
  if (effectiveReadonly.value || sourceMode.value) return
  if (event.target === event.currentTarget) {
    uEditorRef.value?.editor?.commands.focus('end')
  }
}

function handleSubmitShortcut() {
  if (isDocument.value && !props.submitOnModEnter) {
    emit('save', localMarkdown.value)
    return
  }
  emit('submitShortcut')
}

function toggleSourceMode() {
  if (effectiveReadonly.value) return
  sourceMode.value = !sourceMode.value
}

function enterEdit() {
  if (effectiveReadonly.value) return
  if (sourceMode.value) {
    void nextTick(() => {
      autoResizeTextarea()
      textareaRef.value?.focus()
    })
    return
  }
  void nextTick(() => {
    uEditorRef.value?.editor?.commands.focus('end')
  })
}

const uEditorProps = computed(() => ({
  handlePaste: (_view: unknown, event: ClipboardEvent) => {
    if (effectiveReadonly.value) return false
    const images = extractImageFilesFromDataTransfer(event.clipboardData)
    if (images.length === 0) return false
    event.preventDefault()
    void uploadFiles(images)
    return true
  },
  handleDrop: (_view: unknown, event: DragEvent) => {
    if (effectiveReadonly.value) return false
    const images = extractImageFilesFromDataTransfer(event.dataTransfer)
    if (images.length === 0) return false
    event.preventDefault()
    void uploadFiles(images)
    return true
  },
  handleKeyDown: (_view: unknown, event: KeyboardEvent) => {
    const mod = event.metaKey || event.ctrlKey
    if (!mod) return false
    if (event.key.toLowerCase() === 's') {
      event.preventDefault()
      emit('save', localMarkdown.value)
      return true
    }
    if (event.key === 'Enter') {
      event.preventDefault()
      handleSubmitShortcut()
      return true
    }
    return false
  }
}))

function flushPendingContent(): string {
  const { value, shouldEmit } = resolveFlushedEditorMarkdown({
    sourceMode: sourceMode.value,
    isFocused: isEditorFocused.value,
    hasUserEdited: hasUserEdited.value,
    rawModelValue: baselineRawMarkdown.value,
    localMarkdown: localMarkdown.value,
    baselineSerialized: baselineSerializedMarkdown.value,
    readSourceValue: () => textareaRef.value?.value ?? localMarkdown.value,
    readEditorMarkdown: () => uEditorRef.value?.editor?.getMarkdown() ?? localMarkdown.value
  })
  if (shouldEmit) {
    localMarkdown.value = value
    emit('update:modelValue', value)
  }
  return value
}

function resetAfterSubmit() {
  sourceMode.value = false
  resetEditBaseline('')
  uploadError.value = null
  closeAutocomplete()
  localMarkdown.value = ''
  uEditorRef.value?.editor?.commands.clearContent()
  void nextTick(() => autoResizeTextarea())
}

defineExpose({
  triggerFilePicker,
  enterEdit,
  flushPendingContent,
  resetAfterSubmit
})
</script>

<template>
  <div class="contents">
  <!-- Compact 模式：评论区一体式圆角框，内嵌无感 UEditor + Bubble Toolbar + </> 源码切换 -->
  <div
    v-if="isCompact"
    class="rounded-lg border border-default bg-white dark:bg-elevated/75 transition-colors focus-within:border-primary/60"
  >
    <EditorUploadErrorBanner :error="uploadError" class="rounded-t-lg" @dismiss="uploadError = null" />

    <div class="px-3.5 pt-3 pb-2" @click="handleContainerClick">
      <MarkdownSourceTextarea
        v-if="sourceMode"
        ref="sourceTextareaRef"
        :value="localMarkdown"
        :rows="minRows ?? 2"
        :readonly="effectiveReadonly"
        :disabled="disabled"
        :placeholder="effectivePlaceholder"
        :save-on-mod-s="false"
        textarea-class="w-full resize-none overflow-hidden bg-transparent font-mono text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none [field-sizing:content]"
        @input="handleSourceInput"
        @focus="handleFocus"
        @blur="handleBlur"
        @paste="handleSourcePaste"
        @drop="handleSourceDrop"
        @submit-shortcut="handleSubmitShortcut"
      />
      <UEditor
        v-else
        ref="uEditorRef"
        :model-value="localMarkdown"
        content-type="markdown"
        :editable="!effectiveReadonly"
        :image="false"
        :mention="false"
        :placeholder="effectivePlaceholder"
        :extensions="customExtensions"
        :editor-props="uEditorProps"
        :on-focus="handleFocus"
        :on-blur="handleBlur"
        class="atlas-ueditor w-full"
        :ui="{ base: `${editorMinHeightClass} px-0 sm:px-0 focus:outline-none` }"
        @update:model-value="handleEditorUpdate"
      >
        <template #default="{ editor }">
          <UEditorToolbar v-if="!effectiveReadonly" :editor="editor" :items="BUBBLE_TOOLBAR_ITEMS" layout="bubble" size="xs" />
        </template>
      </UEditor>
    </div>

    <div class="flex flex-wrap items-center justify-between gap-2 px-2.5 pb-2 pt-0.5">
      <div class="flex flex-wrap items-center gap-1">
        <EditorUploadActions
          v-if="!effectiveReadonly"
          ref="uploadActionsRef"
          compact
          :loading="uploading"
          :disabled="isUploadBlocked"
          @picker-open="pickingFile = true"
          @picker-close="pickingFile = false"
          @select-files="uploadFiles"
        />
        <slot name="actions-left" :preview="false" :source-mode="sourceMode" :uploading="uploading" :trigger-upload="triggerFilePicker" />
      </div>
      <div class="ml-auto flex items-center gap-1.5">
        <UButton
          v-if="!effectiveReadonly"
          data-editor-mode-toggle
          size="sm"
          :color="sourceMode ? 'primary' : 'neutral'"
          :variant="sourceMode ? 'soft' : 'ghost'"
          icon="i-lucide-code-xml"
          :ui="{ base: 'min-h-10 min-w-10 justify-center px-0 sm:min-h-0 sm:min-w-0 sm:px-1.5 sm:py-1', leadingIcon: 'size-5 sm:size-4' }"
          :title="sourceMode ? '返回可视化编辑' : '切换 Markdown 源码'"
          :aria-label="sourceMode ? '返回可视化编辑' : '切换 Markdown 源码'"
          @mousedown.prevent
          @click="toggleSourceMode"
        />
        <span v-if="!effectiveReadonly && hasRightSlot" class="h-4 w-px bg-default" aria-hidden="true" />
        <slot name="actions-right" :preview="false" :source-mode="sourceMode" :uploading="uploading" :submit="() => emit('submitShortcut')" />
      </div>
    </div>
  </div>

  <!-- Document 无边框文档模式：始终挂载同一 UEditor 实例，点击即落光标无感编辑 -->
  <div v-else-if="isDocument" class="space-y-1.5">
    <EditorUploadErrorBanner :error="uploadError" variant="standalone" @dismiss="uploadError = null" />

    <div
      v-if="sourceMode && !effectiveReadonly"
      class="rounded-lg border border-default bg-white dark:bg-elevated/75 p-3 focus-within:border-primary/60 transition-colors"
    >
      <MarkdownSourceTextarea
        ref="sourceTextareaRef"
        :value="localMarkdown"
        :rows="minRows ?? 6"
        :readonly="effectiveReadonly"
        :disabled="disabled"
        :placeholder="effectivePlaceholder"
        @input="handleSourceInput"
        @focus="handleFocus"
        @blur="handleBlur"
        @paste="handleSourcePaste"
        @drop="handleSourceDrop"
        @save="emit('save', localMarkdown)"
        @submit-shortcut="handleSubmitShortcut"
      />
    </div>
    <div
      v-else
      class="rounded-lg -mx-2 px-2 py-1.5 transition-colors hover:bg-muted/40 dark:hover:bg-elevated/35"
      @click="handleContainerClick"
    >
      <UEditor
        ref="uEditorRef"
        :model-value="localMarkdown"
        content-type="markdown"
        :editable="!effectiveReadonly"
        :image="false"
        :mention="false"
        :placeholder="effectivePlaceholder"
        :extensions="customExtensions"
        :editor-props="uEditorProps"
        :on-focus="handleFocus"
        :on-blur="handleBlur"
        class="atlas-ueditor w-full"
        :ui="{ base: `${editorMinHeightClass} px-0 sm:px-0 focus:outline-none` }"
        @update:model-value="handleEditorUpdate"
      >
        <template #default="{ editor }">
          <UEditorToolbar v-if="!effectiveReadonly" :editor="editor" :items="BUBBLE_TOOLBAR_ITEMS" layout="bubble" size="xs" />
        </template>
      </UEditor>
    </div>

    <div v-if="!effectiveReadonly" class="flex flex-wrap items-center justify-between gap-2 pt-0.5">
      <div class="flex flex-wrap items-center gap-1">
        <EditorUploadActions
          ref="uploadActionsRef"
          :loading="uploading"
          :disabled="isUploadBlocked"
          @picker-open="pickingFile = true"
          @picker-close="pickingFile = false"
          @select-files="uploadFiles"
        />
        <slot name="actions-left" :preview="false" :source-mode="sourceMode" :uploading="uploading" :trigger-upload="triggerFilePicker" />
      </div>
      <div class="ml-auto flex items-center gap-1.5">
        <UButton
          data-editor-mode-toggle
          size="sm"
          :color="sourceMode ? 'primary' : 'neutral'"
          :variant="sourceMode ? 'soft' : 'ghost'"
          icon="i-lucide-code-xml"
          :label="sourceMode ? '可视化' : '源码'"
          :ui="{ base: 'min-h-10 px-3 text-sm sm:min-h-0 sm:px-2 sm:py-1 sm:text-xs', leadingIcon: 'size-5 sm:size-4' }"
          :title="sourceMode ? '返回可视化编辑' : '切换 Markdown 源码'"
          @mousedown.prevent
          @click="toggleSourceMode"
        />
        <slot name="actions-right" :preview="false" :source-mode="sourceMode" :uploading="uploading" :submit="handleBlur" />
      </div>
    </div>
  </div>

  <!-- Default 标准模式：新建任务页/弹窗，延续无感 UEditor + 底部克制源码/附件入口 -->
  <div
    v-else
    class="transition-colors"
    :class="isBorderless ? 'bg-transparent rounded-none border-0' : 'bg-white dark:bg-elevated/60 rounded-lg border border-default focus-within:border-primary/60'"
  >
    <EditorUploadErrorBanner :error="uploadError" class="rounded-t-lg" @dismiss="uploadError = null" />

    <div :class="isBorderless ? 'py-1' : 'p-3.5'" @click="handleContainerClick">
      <MarkdownSourceTextarea
        v-if="sourceMode && !effectiveReadonly"
        ref="sourceTextareaRef"
        :value="localMarkdown"
        :rows="minRows ?? 7"
        :readonly="effectiveReadonly"
        :disabled="disabled"
        :placeholder="effectivePlaceholder"
        @input="handleSourceInput"
        @focus="handleFocus"
        @blur="handleBlur"
        @paste="handleSourcePaste"
        @drop="handleSourceDrop"
        @save="emit('save', localMarkdown)"
        @submit-shortcut="handleSubmitShortcut"
      />
      <UEditor
        v-else
        ref="uEditorRef"
        :model-value="localMarkdown"
        content-type="markdown"
        :editable="!effectiveReadonly"
        :image="false"
        :mention="false"
        :placeholder="effectivePlaceholder"
        :extensions="customExtensions"
        :editor-props="uEditorProps"
        :on-focus="handleFocus"
        :on-blur="handleBlur"
        class="atlas-ueditor w-full"
        :ui="{ base: `${editorMinHeightClass} px-0 sm:px-0 focus:outline-none` }"
        @update:model-value="handleEditorUpdate"
      >
        <template #default="{ editor }">
          <UEditorToolbar v-if="!effectiveReadonly" :editor="editor" :items="BUBBLE_TOOLBAR_ITEMS" layout="bubble" size="xs" />
        </template>
      </UEditor>
    </div>

    <div
      v-if="!effectiveReadonly || hasDefaultFooterSlots"
      class="flex flex-wrap items-center justify-between gap-2 pt-1.5"
      :class="isBorderless ? 'border-t border-default/40' : 'border-t border-default/60 px-3 pb-2'"
    >
      <div class="flex flex-wrap items-center gap-1">
        <EditorUploadActions
          v-if="!effectiveReadonly"
          ref="uploadActionsRef"
          :loading="uploading"
          :disabled="isUploadBlocked"
          @picker-open="pickingFile = true"
          @picker-close="pickingFile = false"
          @select-files="uploadFiles"
        />
        <slot name="actions-left" :preview="false" :source-mode="sourceMode" :uploading="uploading" :trigger-upload="triggerFilePicker" />
      </div>
      <div class="ml-auto flex items-center gap-1.5">
        <UButton
          v-if="!effectiveReadonly"
          data-editor-mode-toggle
          size="sm"
          :color="sourceMode ? 'primary' : 'neutral'"
          :variant="sourceMode ? 'soft' : 'ghost'"
          icon="i-lucide-code-xml"
          :label="sourceMode ? '可视化' : '源码'"
          :ui="{ base: 'min-h-10 px-3 text-sm sm:min-h-0 sm:px-2 sm:py-1 sm:text-xs', leadingIcon: 'size-5 sm:size-4' }"
          :title="sourceMode ? '返回可视化编辑' : '切换 Markdown 源码'"
          @mousedown.prevent
          @click="toggleSourceMode"
        />
        <slot name="actions-right" :preview="false" :source-mode="sourceMode" :uploading="uploading" :submit="() => emit('submitShortcut')" />
      </div>
    </div>

    <TaskReferencePopover
      ref="refPopoverRef"
      :open="autocompleteState.active && !sourceMode && !effectiveReadonly"
      :query="autocompleteState.query"
      :project-id="projectId"
      :rect="autocompleteState.rect"
      @select="handleAutocompleteSelect"
      @close="closeAutocomplete"
    />
  </div>
  </div>
</template>
