<script setup lang="ts">
import type { AttachmentItem } from '~/types/atlas'
import {
  ATTACHMENT_KIND_META,
  classifyAttachment,
  formatFileSize,
  isPreviewableKind
} from '~/utils/attachmentPreview'
import { prepareImageForUpload } from '~/utils/imageCompression'
import { ATTACHMENT_ACCEPT, formatAttachmentMarkdown } from '~/utils/attachments'

const props = defineProps<{
  taskId: string
  projectId?: string | null
  disabled?: boolean
}>()

const api = useAtlasApi()
const toast = useToast()
const preview = useAttachmentPreview()

const items = ref<AttachmentItem[]>([])
const uploading = ref(false)
const confirmDeleteId = ref<string | null>(null)
const fileInput = ref<HTMLInputElement | null>(null)
const imageInput = ref<HTMLInputElement | null>(null)
const cameraInput = ref<HTMLInputElement | null>(null)
let confirmTimer: ReturnType<typeof setTimeout> | null = null
let loadSeq = 0

const entries = computed(() =>
  items.value.map(item => {
    const kind = classifyAttachment(item.fileName, item.contentType)
    return { item, kind, meta: ATTACHMENT_KIND_META[kind], previewable: isPreviewableKind(kind) }
  })
)

async function load() {
  if (!props.taskId || props.disabled) {
    items.value = []
    return
  }
  const seq = ++loadSeq
  try {
    const list = await api.listAttachments({ taskId: props.taskId })
    if (seq === loadSeq) items.value = list
  } catch {
    // 附件区为附属信息，加载失败时保持零占位，不打扰主流程
    if (seq === loadSeq) items.value = []
  }
}

watch(() => [props.taskId, props.disabled], () => { void load() }, { immediate: true })
watch(preview.attachmentsVersion, () => { void load() })

function openPreview(item: AttachmentItem) {
  const kind = classifyAttachment(item.fileName, item.contentType)
  if (item.isImage || kind === 'image') {
    const imageTargets = items.value
      .filter(x => x.isImage || classifyAttachment(x.fileName, x.contentType) === 'image')
      .map(x => ({
        url: x.url,
        fileName: x.fileName,
        contentType: x.contentType,
        sizeBytes: x.sizeBytes,
        isImage: true
      }))
    const idx = imageTargets.findIndex(x => x.url === item.url)
    preview.openImageLightbox(imageTargets, idx >= 0 ? idx : 0)
    return
  }
  preview.open({
    url: item.url,
    fileName: item.fileName,
    contentType: item.contentType,
    sizeBytes: item.sizeBytes,
    isImage: item.isImage
  })
}

async function copyLink(item: AttachmentItem) {
  const md = formatAttachmentMarkdown(item.fileName, api.authClient.resolveUrl(item.url), item.isImage)
  try {
    await navigator.clipboard.writeText(md)
    toast.add({ title: '已复制 Markdown 链接', color: 'success' })
  } catch {
    toast.add({ title: '复制失败', color: 'error' })
  }
}

async function download(item: AttachmentItem) {
  try {
    await api.downloadAttachment(item.url, item.fileName)
  } catch (err) {
    toast.add({ title: '下载失败', description: err instanceof Error ? err.message : undefined, color: 'error' })
  }
}

// 删除二次确认：首次点击进入 3 秒确认态，再次点击才真正删除
async function requestDelete(item: AttachmentItem) {
  if (confirmDeleteId.value !== item.id) {
    confirmDeleteId.value = item.id
    if (confirmTimer) clearTimeout(confirmTimer)
    confirmTimer = setTimeout(() => { confirmDeleteId.value = null }, 3000)
    return
  }
  confirmDeleteId.value = null
  try {
    await api.deleteAttachment(item.id)
    items.value = items.value.filter(x => x.id !== item.id)
    toast.add({ title: '附件已删除', color: 'neutral' })
  } catch (err) {
    toast.add({ title: '删除失败', description: err instanceof Error ? err.message : undefined, color: 'error' })
  }
}

async function handleFiles(event: Event) {
  const input = event.target as HTMLInputElement
  const files = Array.from(input.files ?? [])
  input.value = ''
  if (files.length === 0) return
  uploading.value = true
  try {
    for (const rawFile of files) {
      const file = await prepareImageForUpload(rawFile)
      await api.uploadAttachment(file, { projectId: props.projectId ?? undefined, taskId: props.taskId })
    }
    await load()
  } catch (err) {
    toast.add({ title: '上传失败', description: err instanceof Error ? err.message : undefined, color: 'error' })
  } finally {
    uploading.value = false
  }
}

onBeforeUnmount(() => {
  if (confirmTimer) clearTimeout(confirmTimer)
})
</script>

<template>
  <div>
    <!-- 零空态：无附件时完全不渲染任何占位 -->
    <section v-if="entries.length > 0" class="flex flex-wrap items-center gap-1.5 py-2" aria-label="任务附件">
      <div
        v-for="entry in entries"
        :key="entry.item.id"
        class="group flex max-w-full items-center gap-1.5 rounded-lg border border-default bg-elevated/30 py-1 pl-2 pr-1 text-xs"
      >
        <button
          type="button"
          class="flex min-w-0 items-center gap-1.5 text-left"
          :title="entry.previewable ? '点击预览' : '该类型请下载查看'"
          @click="entry.previewable ? openPreview(entry.item) : download(entry.item)"
        >
          <UIcon :name="entry.meta.icon" class="size-3.5 shrink-0" :class="entry.meta.colorClass" />
          <span class="max-w-44 truncate text-default">{{ entry.item.fileName }}</span>
          <span class="shrink-0 tabular-nums text-muted">{{ formatFileSize(entry.item.sizeBytes) }}</span>
        </button>
        <div class="flex shrink-0 items-center">
          <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-link" aria-label="复制 Markdown 链接" @click="copyLink(entry.item)" />
          <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-download" aria-label="下载" @click="download(entry.item)" />
          <UButton
            size="xs"
            :color="confirmDeleteId === entry.item.id ? 'error' : 'neutral'"
            :variant="confirmDeleteId === entry.item.id ? 'soft' : 'ghost'"
            :icon="confirmDeleteId === entry.item.id ? undefined : 'i-lucide-trash-2'"
            :label="confirmDeleteId === entry.item.id ? '确认删除' : undefined"
            aria-label="删除附件"
            :disabled="disabled"
            @click="requestDelete(entry.item)"
          />
        </div>
      </div>
      <UButton
        size="xs"
        color="neutral"
        variant="ghost"
        icon="i-lucide-image"
        label="图片"
        class="min-h-8 sm:min-h-0"
        :loading="uploading"
        :disabled="disabled"
        @click="imageInput?.click()"
      />
      <UButton
        size="xs"
        color="neutral"
        variant="ghost"
        icon="i-lucide-camera"
        label="拍照"
        class="min-h-8 sm:hidden"
        :loading="uploading"
        :disabled="disabled"
        @click="cameraInput?.click()"
      />
      <UButton
        size="xs"
        color="neutral"
        variant="ghost"
        icon="i-lucide-paperclip"
        label="文件"
        class="min-h-8 sm:min-h-0"
        :loading="uploading"
        :disabled="disabled"
        @click="fileInput?.click()"
      />
      <input ref="imageInput" type="file" multiple accept="image/*" class="hidden" @change="handleFiles">
      <input ref="cameraInput" type="file" accept="image/*" capture="environment" class="hidden" @change="handleFiles">
      <input ref="fileInput" type="file" multiple class="hidden" :accept="ATTACHMENT_ACCEPT" @change="handleFiles">
    </section>
  </div>
</template>
