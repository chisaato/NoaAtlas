<script setup lang="ts">
import { ATTACHMENT_ACCEPT } from '~/utils/attachments'

const props = withDefaults(defineProps<{
  disabled?: boolean
  loading?: boolean
  compact?: boolean
}>(), {
  disabled: false,
  loading: false,
  compact: false
})

const emit = defineEmits<{
  selectFiles: [files: File[]]
  pickerOpen: []
  pickerClose: []
}>()

const imageInputRef = ref<HTMLInputElement | null>(null)
const cameraInputRef = ref<HTMLInputElement | null>(null)
const fileInputRef = ref<HTMLInputElement | null>(null)

function openInput(input: HTMLInputElement | null) {
  if (props.disabled || props.loading || !input) return
  emit('pickerOpen')
  const resetPicking = () => {
    emit('pickerClose')
    window.removeEventListener('focus', resetPicking)
  }
  window.addEventListener('focus', resetPicking, { once: true })
  input.click()
}

function handleChange(event: Event) {
  emit('pickerClose')
  const input = event.target as HTMLInputElement
  const files = Array.from(input.files ?? [])
  input.value = ''
  if (files.length === 0) return
  emit('selectFiles', files)
}

function triggerFilePicker() {
  openInput(fileInputRef.value)
}

function triggerImagePicker() {
  openInput(imageInputRef.value)
}

defineExpose({ triggerFilePicker, triggerImagePicker })
</script>

<template>
  <div class="inline-flex items-center gap-1.5 sm:gap-1">
    <input
      ref="imageInputRef"
      type="file"
      multiple
      accept="image/*"
      class="hidden"
      @change="handleChange"
    >
    <input
      ref="cameraInputRef"
      type="file"
      accept="image/*"
      capture="environment"
      class="hidden"
      @change="handleChange"
    >
    <input
      ref="fileInputRef"
      type="file"
      multiple
      :accept="ATTACHMENT_ACCEPT"
      class="hidden"
      @change="handleChange"
    >

    <UButton
      size="sm"
      color="neutral"
      variant="ghost"
      icon="i-lucide-image"
      :ui="{ base: 'min-h-10 min-w-10 justify-center px-0 sm:min-h-0 sm:min-w-0 sm:px-1.5 sm:py-1', leadingIcon: 'size-5 sm:size-4' }"
      :disabled="disabled || loading"
      :title="disabled ? '需联网操作' : '选择图片'"
      aria-label="选择图片"
      @mousedown.prevent
      @click="openInput(imageInputRef)"
    />
    <UButton
      size="sm"
      color="neutral"
      variant="ghost"
      icon="i-lucide-camera"
      class="sm:hidden"
      :ui="{ base: 'min-h-10 min-w-10 justify-center px-0 sm:min-h-0 sm:min-w-0 sm:px-1.5 sm:py-1', leadingIcon: 'size-5 sm:size-4' }"
      :disabled="disabled || loading"
      :title="disabled ? '需联网操作' : '拍照上传'"
      aria-label="拍照上传"
      @mousedown.prevent
      @click="openInput(cameraInputRef)"
    />
    <UButton
      size="sm"
      color="neutral"
      variant="ghost"
      icon="i-lucide-paperclip"
      :ui="compact
        ? { base: 'min-h-10 min-w-10 justify-center px-0 sm:min-h-0 sm:min-w-0 sm:px-1.5 sm:py-1', leadingIcon: 'size-5 sm:size-4' }
        : { base: 'min-h-10 px-3 text-sm sm:min-h-0 sm:px-2 sm:py-1 sm:text-xs', leadingIcon: 'size-5 sm:size-4' }"
      :loading="loading"
      :disabled="disabled"
      :label="compact ? undefined : (loading ? '上传中' : '附件')"
      :title="disabled ? '需联网操作' : '上传附件'"
      aria-label="上传附件"
      @mousedown.prevent
      @click="openInput(fileInputRef)"
    />
  </div>
</template>
