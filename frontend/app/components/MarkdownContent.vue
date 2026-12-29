<script setup lang="ts">
import { classifyAttachment, isPreviewableKind } from '~/utils/attachmentPreview'
import { isProtectedAttachmentUrl } from '~/utils/attachments'
import { parseMarkdownBlocks } from '~/utils/markdown'

const props = defineProps<{
  content: string
  placeholder?: string
  interactiveChecklist?: boolean
}>()

const emit = defineEmits<{
  navigateTask: [idOrKey: string]
  toggleChecklist: [lineIndex: number]
}>()

const config = useRuntimeConfig()
const api = useAtlasApi()
const preview = useAttachmentPreview()

const blobUrlMap = reactive<Record<string, string>>({})
const pendingBlobLoads = new Set<string>()
const linkError = ref<string | null>(null)

const blocks = computed(() => parseMarkdownBlocks(props.content))

const allImages = computed(() => {
  const list: Array<{ url: string; fileName: string; isImage: boolean }> = []
  for (const block of blocks.value) {
    for (const seg of block.segments) {
      if (seg.kind === 'image' && seg.url) {
        list.push({
          url: seg.url,
          fileName: seg.text || '图片',
          isImage: true
        })
      }
    }
  }
  return list
})

function handlePreviewImage(payload: { url: string; alt: string }) {
  const images = allImages.value
  const idx = images.findIndex(item => item.url === payload.url)
  if (idx >= 0) {
    preview.openImageLightbox(images, idx)
    return
  }
  preview.openImageLightbox([{ url: payload.url, fileName: payload.alt || '图片', isImage: true }], 0)
}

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
      // 鉴权失败或文件缺失时保留占位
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

async function openProtectedLink(url: string) {
  linkError.value = null
  if (!isProtectedAttachmentUrl(url, config.public.apiBaseUrl)) {
    window.open(url, '_blank', 'noopener,noreferrer')
    return
  }
  try {
    // 可预览的文本类附件（.md/.txt/.json）优先走只读预览面板；其余保持新标签页打开
    if (preview.hostMounted.value) {
      const content = await api.fetchAttachmentContent(url)
      const name = content.fileName ?? ''
      if (isPreviewableKind(classifyAttachment(name, content.contentType))) {
        const kind = classifyAttachment(name, content.contentType)
        if (kind === 'image') {
          preview.openImageLightbox([{ url, fileName: name || '图片', contentType: content.contentType, sizeBytes: content.blob.size, isImage: true }], 0)
          return
        }
        preview.open({ url, fileName: name || '附件', contentType: content.contentType, sizeBytes: content.blob.size })
        return
      }
    }
    const objectUrl = blobUrlMap[url] ?? await api.fetchAttachmentBlobUrl(url)
    blobUrlMap[url] = objectUrl
    window.open(objectUrl, '_blank', 'noopener,noreferrer')
  } catch {
    linkError.value = '无法打开附件，请确认已登录且具有访问权限。'
  }
}

defineExpose({
  ensureProtectedImageLoaded
})
</script>

<template>
  <div class="text-sm leading-relaxed space-y-2">
    <div v-if="linkError" class="rounded-md bg-error/10 px-2.5 py-1 text-xs text-error">
      {{ linkError }}
    </div>

    <div v-if="!content?.trim()" class="text-sm text-muted">
      {{ placeholder || '' }}
    </div>

    <template v-else>
      <template v-for="(block, idx) in blocks" :key="idx">
        <hr v-if="block.type === 'hr'" class="border-default/60 my-2">

        <pre
          v-else-if="block.type === 'code'"
          class="rounded-md bg-elevated px-3 py-2 font-mono text-xs text-default overflow-x-auto"
        ><code>{{ block.text }}</code></pre>

        <h1 v-else-if="block.type === 'h1'" class="text-base font-semibold text-default pt-1">
          <MarkdownInlineSegments
            :segments="block.segments"
            :resolve-image-src="resolveImageSrc"
            @navigate-task="emit('navigateTask', $event)"
            @open-link="openProtectedLink"
            @preview-image="handlePreviewImage"
          />
        </h1>

        <h2 v-else-if="block.type === 'h2'" class="text-sm font-semibold text-default pt-1">
          <MarkdownInlineSegments
            :segments="block.segments"
            :resolve-image-src="resolveImageSrc"
            @navigate-task="emit('navigateTask', $event)"
            @open-link="openProtectedLink"
            @preview-image="handlePreviewImage"
          />
        </h2>

        <h3 v-else-if="block.type === 'h3'" class="text-xs font-semibold uppercase tracking-wide text-muted pt-1">
          <MarkdownInlineSegments
            :segments="block.segments"
            :resolve-image-src="resolveImageSrc"
            reset-heading-styles
            bold-class="text-default"
            @navigate-task="emit('navigateTask', $event)"
            @open-link="openProtectedLink"
            @preview-image="handlePreviewImage"
          />
        </h3>

        <div v-else-if="block.type === 'task'" class="flex items-start gap-1.5">
          <button
            v-if="interactiveChecklist"
            type="button"
            :aria-label="block.checked ? '取消勾选待办项' : '勾选待办项'"
            :aria-pressed="block.checked"
            class="-m-1.5 mr-0 flex shrink-0 items-center justify-center p-2 cursor-pointer"
            @click.stop="emit('toggleChecklist', block.lineIndex)"
          >
            <span
              class="flex size-4 items-center justify-center rounded border transition-colors"
              :class="block.checked ? 'border-success bg-success/15 text-success' : 'border-muted hover:border-primary'"
            >
              <UIcon v-if="block.checked" name="i-lucide-check" class="size-3" />
            </span>
          </button>
          <span
            v-else
            class="mt-0.5 flex size-4 shrink-0 items-center justify-center rounded border"
            :class="block.checked ? 'border-success bg-success/15 text-success' : 'border-muted'"
            aria-hidden="true"
          >
            <UIcon v-if="block.checked" name="i-lucide-check" class="size-3" />
          </span>
          <span class="pt-0.5" :class="{ 'line-through text-muted': block.checked }">
            <MarkdownInlineSegments
              :segments="block.segments"
              :resolve-image-src="resolveImageSrc"
              @navigate-task="emit('navigateTask', $event)"
              @open-link="openProtectedLink"
            />
          </span>
        </div>

        <div v-else-if="block.type === 'bullet'" class="flex items-start gap-2 pl-1">
          <span class="mt-2 size-1.5 shrink-0 rounded-full bg-muted" />
          <span>
            <MarkdownInlineSegments
              :segments="block.segments"
              :resolve-image-src="resolveImageSrc"
              @navigate-task="emit('navigateTask', $event)"
              @open-link="openProtectedLink"
            />
          </span>
        </div>

        <blockquote v-else-if="block.type === 'quote'" class="border-l-2 border-primary/50 pl-3 text-muted italic">
          {{ block.text }}
        </blockquote>

        <p v-else-if="block.text" class="text-default">
          <MarkdownInlineSegments
            :segments="block.segments"
            :resolve-image-src="resolveImageSrc"
            @navigate-task="emit('navigateTask', $event)"
            @open-link="openProtectedLink"
            @preview-image="handlePreviewImage"
          />
        </p>

        <div v-else class="h-1.5" />
      </template>
    </template>
  </div>
</template>
