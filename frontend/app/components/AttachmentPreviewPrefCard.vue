<script setup lang="ts">
import {
  ATTACHMENT_PREVIEW_MODE_OPTIONS,
  readAttachmentPreviewMode,
  writeAttachmentPreviewMode,
  type AttachmentPreviewMode
} from '~/utils/attachmentPreviewPref'

const mode = ref<AttachmentPreviewMode>('drawer')

onMounted(() => {
  mode.value = readAttachmentPreviewMode()
})

function select(next: AttachmentPreviewMode) {
  mode.value = next
  writeAttachmentPreviewMode(next)
}
</script>

<template>
  <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
    <div>
      <h2 class="text-sm font-semibold text-default">附件预览默认方式</h2>
      <p class="mt-0.5 text-xs text-muted">点击任务附件（.md / .txt / .json / 图片）时的只读预览形态，仅保存在当前浏览器。</p>
    </div>
    <div class="grid gap-2 sm:grid-cols-2">
      <button
        v-for="opt in ATTACHMENT_PREVIEW_MODE_OPTIONS"
        :key="opt.value"
        type="button"
        class="rounded-lg border px-3 py-2 text-left transition-colors"
        :class="mode === opt.value ? 'border-primary bg-primary/5' : 'border-default hover:bg-elevated'"
        :aria-pressed="mode === opt.value"
        @click="select(opt.value)"
      >
        <div class="text-sm font-medium text-default">{{ opt.label }}</div>
        <div class="mt-0.5 text-xs text-muted">{{ opt.description }}</div>
      </button>
    </div>
  </section>
</template>
