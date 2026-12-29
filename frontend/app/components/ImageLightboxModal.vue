<script setup lang="ts">
import { formatAttachmentMarkdown, isProtectedAttachmentUrl } from '~/utils/attachments'
import type { AttachmentPreviewTarget } from '~/utils/attachmentPreview'

const props = defineProps<{
  images: AttachmentPreviewTarget[]
  index: number
  current: AttachmentPreviewTarget
}>()

const emit = defineEmits<{
  close: []
  step: [delta: -1 | 1]
}>()

const config = useRuntimeConfig()
const api = useAtlasApi()
const toast = useToast()

const dialogRef = ref<HTMLDialogElement | null>(null)
const blobCache = new Map<string, string>()
const resolvedSrc = ref('')
const loading = ref(false)
const errorText = ref<string | null>(null)

const scale = ref(1)
const translateX = ref(0)
const translateY = ref(0)
const dragging = ref(false)
let dragStartX = 0
let dragStartY = 0
let dragOriginX = 0
let dragOriginY = 0
let loadSeq = 0
let backdropPointerDown = false

const hasMultiple = computed(() => props.images.length > 1)
const isProtected = computed(() => isProtectedAttachmentUrl(props.current.url, config.public.apiBaseUrl))
const imageTransform = computed(() =>
  `translate3d(${translateX.value}px, ${translateY.value}px, 0) scale(${scale.value})`
)

function resetZoom() {
  scale.value = 1
  translateX.value = 0
  translateY.value = 0
}

function clampScale(next: number) {
  return Math.min(4, Math.max(1, Number(next.toFixed(2))))
}

function setScale(next: number) {
  const clamped = clampScale(next)
  scale.value = clamped
  if (clamped === 1) {
    translateX.value = 0
    translateY.value = 0
  }
}

function toggleZoom() {
  if (scale.value > 1) {
    resetZoom()
  } else {
    setScale(2)
  }
}

async function loadCurrent() {
  const item = props.current
  const seq = ++loadSeq
  resetZoom()
  errorText.value = null

  if (!isProtectedAttachmentUrl(item.url, config.public.apiBaseUrl)) {
    loading.value = false
    resolvedSrc.value = item.url
    return
  }

  const cached = blobCache.get(item.url)
  if (cached) {
    loading.value = false
    resolvedSrc.value = cached
    return
  }

  resolvedSrc.value = ''
  loading.value = true
  try {
    const content = await api.fetchAttachmentContent(item.url)
    if (seq !== loadSeq) return
    const objectUrl = URL.createObjectURL(content.blob)
    blobCache.set(item.url, objectUrl)
    resolvedSrc.value = objectUrl
  } catch (err) {
    if (seq !== loadSeq) return
    errorText.value = err instanceof Error ? err.message : '图片加载失败'
  } finally {
    if (seq === loadSeq) loading.value = false
  }
}

watch(() => props.current.url, () => { void loadCurrent() }, { immediate: true })

function handleCancel(event: Event) {
  event.preventDefault()
  emit('close')
}

function handleBackdropPointerDown(event: PointerEvent) {
  backdropPointerDown = event.target === dialogRef.value
}

function handleBackdropPointerUp(event: PointerEvent) {
  if (backdropPointerDown && event.target === dialogRef.value) {
    emit('close')
  }
  backdropPointerDown = false
}

function handleWheel(event: WheelEvent) {
  if (!resolvedSrc.value) return
  event.preventDefault()
  const delta = event.deltaY < 0 ? 0.25 : -0.25
  setScale(scale.value + delta)
}

function handleImagePointerDown(event: PointerEvent) {
  if (scale.value <= 1) return
  event.preventDefault()
  dragging.value = true
  dragStartX = event.clientX
  dragStartY = event.clientY
  dragOriginX = translateX.value
  dragOriginY = translateY.value
  ;(event.currentTarget as HTMLElement)?.setPointerCapture?.(event.pointerId)
}

function handleImagePointerMove(event: PointerEvent) {
  if (!dragging.value) return
  translateX.value = dragOriginX + (event.clientX - dragStartX)
  translateY.value = dragOriginY + (event.clientY - dragStartY)
}

function handleImagePointerUp() {
  dragging.value = false
}

function handleKeydown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    event.preventDefault()
    emit('close')
  } else if (event.key === 'ArrowLeft' && hasMultiple.value) {
    event.preventDefault()
    emit('step', -1)
  } else if (event.key === 'ArrowRight' && hasMultiple.value) {
    event.preventDefault()
    emit('step', 1)
  } else if (event.key === '+' || event.key === '=') {
    event.preventDefault()
    setScale(scale.value + 0.5)
  } else if (event.key === '-') {
    event.preventDefault()
    setScale(scale.value - 0.5)
  } else if (event.key === '0') {
    event.preventDefault()
    resetZoom()
  }
}

async function copyMarkdown() {
  const url = isProtected.value ? api.authClient.resolveUrl(props.current.url) : props.current.url
  const md = formatAttachmentMarkdown(props.current.fileName || 'image', url, true)
  try {
    await navigator.clipboard.writeText(md)
    toast.add({ title: '已复制 Markdown 链接', color: 'success' })
  } catch {
    toast.add({ title: '复制失败', color: 'error' })
  }
}

async function downloadCurrent() {
  if (!isProtected.value) {
    window.open(props.current.url, '_blank', 'noopener,noreferrer')
    return
  }
  try {
    await api.downloadAttachment(props.current.url, props.current.fileName || 'image')
  } catch (err) {
    toast.add({ title: '下载失败', description: err instanceof Error ? err.message : undefined, color: 'error' })
  }
}

onMounted(() => {
  const el = dialogRef.value
  if (el && !el.open) {
    el.showModal()
  }
  window.addEventListener('keydown', handleKeydown)
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', handleKeydown)
  const el = dialogRef.value
  if (el?.open) {
    el.close()
  }
  for (const objectUrl of blobCache.values()) {
    URL.revokeObjectURL(objectUrl)
  }
  blobCache.clear()
})
</script>

<template>
  <dialog
    ref="dialogRef"
    :aria-label="`图片预览 ${current.fileName || 'image'}`"
    class="atlas-lightbox m-0 h-dvh w-screen max-h-none max-w-none bg-transparent p-0 text-white"
    @cancel="handleCancel"
    @pointerdown="handleBackdropPointerDown"
    @pointerup="handleBackdropPointerUp"
  >
    <div class="flex h-full w-full flex-col bg-black/88">
      <header class="flex shrink-0 items-center justify-between gap-2 border-b border-white/10 px-3 py-2 pt-safe">
        <div class="flex min-w-0 items-center gap-2">
          <span class="truncate text-sm font-medium text-white">{{ current.fileName || '图片' }}</span>
          <span v-if="hasMultiple" class="shrink-0 rounded-md bg-white/12 px-2 py-0.5 text-xs tabular-nums text-white/85">
            {{ index + 1 }} / {{ images.length }}
          </span>
        </div>
        <div class="flex shrink-0 items-center gap-0.5">
          <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-zoom-out" class="text-white hover:bg-white/10" aria-label="缩小" :disabled="scale <= 1" @click="setScale(scale - 0.5)" />
          <button
            type="button"
            class="min-w-12 rounded-md px-1.5 py-1 text-xs tabular-nums text-white/90 hover:bg-white/10"
            title="重置缩放（0）"
            @click="resetZoom"
          >
            {{ Math.round(scale * 100) }}%
          </button>
          <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-zoom-in" class="text-white hover:bg-white/10" aria-label="放大" :disabled="scale >= 4" @click="setScale(scale + 0.5)" />
          <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-link" class="text-white hover:bg-white/10" aria-label="复制 Markdown 链接" title="复制 Markdown 链接" @click="copyMarkdown" />
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            :icon="isProtected ? 'i-lucide-download' : 'i-lucide-external-link'"
            class="text-white hover:bg-white/10"
            :aria-label="isProtected ? '下载原图' : '新窗口打开'"
            :title="isProtected ? '下载原图' : '新窗口打开'"
            @click="downloadCurrent"
          />
          <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-x" class="text-white hover:bg-white/10" aria-label="关闭（Esc）" title="关闭（Esc）" @click="emit('close')" />
        </div>
      </header>

      <div
        class="relative flex min-h-0 flex-1 items-center justify-center overflow-hidden p-4 select-none"
        @click.self="emit('close')"
        @wheel="handleWheel"
      >
        <button
          v-if="hasMultiple"
          type="button"
          class="absolute left-3 top-1/2 z-10 -translate-y-1/2 flex size-10 items-center justify-center rounded-lg bg-black/55 text-white hover:bg-black/80"
          aria-label="上一张"
          @click.stop="emit('step', -1)"
        >
          <UIcon name="i-lucide-chevron-left" class="size-5" />
        </button>

        <div v-if="loading" class="text-sm text-white/75">图片加载中…</div>
        <div v-else-if="errorText" class="rounded-lg bg-error/20 px-4 py-2 text-xs text-white">{{ errorText }}</div>
        <img
          v-else-if="resolvedSrc"
          :src="resolvedSrc"
          :alt="current.fileName || 'image'"
          class="max-h-full max-w-full object-contain rounded-lg transition-transform duration-100"
          :class="scale > 1 ? (dragging ? 'cursor-grabbing' : 'cursor-grab') : 'cursor-zoom-in'"
          :style="{ transform: imageTransform }"
          draggable="false"
          @click.stop="scale === 1 && toggleZoom()"
          @dblclick.stop="toggleZoom"
          @pointerdown="handleImagePointerDown"
          @pointermove="handleImagePointerMove"
          @pointerup="handleImagePointerUp"
          @pointercancel="handleImagePointerUp"
        >

        <button
          v-if="hasMultiple"
          type="button"
          class="absolute right-3 top-1/2 z-10 -translate-y-1/2 flex size-10 items-center justify-center rounded-lg bg-black/55 text-white hover:bg-black/80"
          aria-label="下一张"
          @click.stop="emit('step', 1)"
        >
          <UIcon name="i-lucide-chevron-right" class="size-5" />
        </button>
      </div>
    </div>
  </dialog>
</template>

<style scoped>
.atlas-lightbox:modal {
  overscroll-behavior: contain;
}
.atlas-lightbox::backdrop {
  background: transparent;
  overflow: hidden;
  overscroll-behavior: contain;
}
</style>
