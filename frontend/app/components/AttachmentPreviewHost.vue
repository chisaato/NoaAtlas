<script setup lang="ts">
import {
  ATTACHMENT_KIND_META,
  classifyAttachment,
  formatFileSize,
  isPreviewableKind,
  previewPanelClass,
  prettyJson,
  type AttachmentKind
} from '~/utils/attachmentPreview'
import { formatAttachmentMarkdown, isProtectedAttachmentUrl } from '~/utils/attachments'
import { getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

const config = useRuntimeConfig()
const api = useAtlasApi()
const toast = useToast()
const preview = useAttachmentPreview()
const { target, mode, wide, gallery, galleryIndex, isLightbox } = preview

const loading = ref(false)
const errorText = ref<string | null>(null)
const textContent = ref('')
const imageUrl = ref<string | null>(null)
const resolvedKind = ref<AttachmentKind>('other')
const resolvedName = ref('')
const resolvedType = ref<string | null>(null)
let loadSeq = 0

const kindMeta = computed(() => ATTACHMENT_KIND_META[resolvedKind.value])
const panelClass = computed(() => previewPanelClass(mode.value, wide.value))
const displayText = computed(() => (resolvedKind.value === 'json' ? prettyJson(textContent.value) : textContent.value))

function releaseImage() {
  if (imageUrl.value && imageUrl.value.startsWith('blob:')) {
    URL.revokeObjectURL(imageUrl.value)
  }
  imageUrl.value = null
}

async function load() {
  const current = target.value
  const seq = ++loadSeq
  releaseImage()
  textContent.value = ''
  errorText.value = null
  if (!current || isLightbox.value) return

  resolvedName.value = current.fileName
  resolvedType.value = current.contentType ?? null
  resolvedKind.value = classifyAttachment(current.fileName, current.contentType)
  if (resolvedKind.value === 'image' && !isProtectedAttachmentUrl(current.url, config.public.apiBaseUrl)) {
    imageUrl.value = current.url
    return
  }
  if (resolvedKind.value === 'other' || resolvedKind.value === 'pdf' || resolvedKind.value === 'zip') {
    // 不可预览：仅展示元信息卡片，无需拉取内容
    if (!current.contentType) {
      // 内链打开时元信息未知，拉取一次以确认真实类型（命中短期缓存）
    } else {
      return
    }
  }

  loading.value = true
  try {
    const content = await api.fetchAttachmentContent(current.url)
    if (seq !== loadSeq) return
    resolvedType.value = content.contentType || current.contentType || null
    resolvedName.value = current.fileName || content.fileName || '附件'
    resolvedKind.value = classifyAttachment(resolvedName.value, resolvedType.value)
    if (resolvedKind.value === 'image') {
      imageUrl.value = URL.createObjectURL(content.blob)
    } else if (isPreviewableKind(resolvedKind.value)) {
      textContent.value = await content.blob.text()
    }
  } catch (err) {
    if (seq !== loadSeq) return
    errorText.value = err instanceof Error ? err.message : '附件加载失败'
  } finally {
    if (seq === loadSeq) loading.value = false
  }
}

watch([() => target.value?.url, isLightbox], () => { void load() }, { immediate: true })

function onKeydown(event: KeyboardEvent) {
  if (isLightbox.value) return
  if (event.key === 'Escape' && target.value) {
    event.preventDefault()
    preview.close()
  }
}

onMounted(() => {
  preview.hostCount.value += 1
  window.addEventListener('keydown', onKeydown)
})
onBeforeUnmount(() => {
  preview.hostCount.value = Math.max(0, preview.hostCount.value - 1)
  window.removeEventListener('keydown', onKeydown)
  preview.close()
  releaseImage()
})

async function copyLink() {
  const current = target.value
  if (!current) return
  const md = formatAttachmentMarkdown(resolvedName.value, api.authClient.resolveUrl(current.url), resolvedKind.value === 'image')
  try {
    await navigator.clipboard.writeText(md)
    toast.add({ title: '已复制 Markdown 链接', color: 'success' })
  } catch {
    toast.add({ title: '复制失败', color: 'error' })
  }
}

async function download() {
  const current = target.value
  if (!current) return
  try {
    await api.downloadAttachment(current.url, resolvedName.value || 'attachment')
  } catch (err) {
    toast.add({ title: '下载失败', description: err instanceof Error ? err.message : undefined, color: 'error' })
  }
}

function handleNavigateTask(idOrKey: string) {
  preview.close()
  const ws = useAtlasWorkspace()
  const wsId = ws.activeWorkspaceId.value
  const path = wsId
    ? getWorkspaceTaskPath(wsId, idOrKey)
    : `/tasks/${encodeURIComponent(idOrKey)}`
  void navigateTo(path)
}
</script>

<template>
  <Teleport to="body">
    <ImageLightboxModal
      v-if="target && isLightbox"
      :images="gallery"
      :index="galleryIndex"
      :current="target"
      @close="preview.close()"
      @step="preview.stepGallery"
    />
    <div v-else-if="target" class="fixed inset-0 z-50" role="dialog" aria-modal="true" :aria-label="`附件预览 ${resolvedName}`">
      <div class="absolute inset-0 bg-black/40 hidden md:block" @click="preview.close()" />
      <section class="fixed flex flex-col bg-default shadow-xl overflow-hidden" :class="panelClass">
        <header class="flex shrink-0 items-center gap-2 border-b border-default px-3 py-2 pt-safe">
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-arrow-left"
            aria-label="返回"
            class="md:hidden"
            @click="preview.close()"
          />
          <UIcon :name="kindMeta.icon" class="hidden size-4 shrink-0 md:block" :class="kindMeta.colorClass" />
          <div class="min-w-0 flex-1">
            <div class="truncate text-sm font-medium text-default">{{ resolvedName }}</div>
            <div class="truncate text-xs text-muted">
              {{ kindMeta.label }}<template v-if="target.sizeBytes != null"> · {{ formatFileSize(target.sizeBytes) }}</template>
            </div>
          </div>
          <div class="flex shrink-0 items-center gap-0.5">
            <UButton
              v-if="mode === 'drawer'"
              size="xs"
              color="neutral"
              variant="ghost"
              :icon="wide ? 'i-lucide-minimize-2' : 'i-lucide-maximize-2'"
              :label="wide ? '标准' : '加宽'"
              class="hidden md:inline-flex"
              @click="wide = !wide"
            />
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              :icon="mode === 'drawer' ? 'i-lucide-app-window' : 'i-lucide-panel-right'"
              :label="mode === 'drawer' ? '切换为弹窗' : '切换为右侧面板'"
              class="hidden md:inline-flex"
              @click="preview.switchMode()"
            />
            <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-link" aria-label="复制 Markdown 链接" title="复制 Markdown 链接" @click="copyLink" />
            <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-download" aria-label="下载原文件" title="下载原文件" @click="download" />
            <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-x" aria-label="关闭（Esc）" title="关闭（Esc）" class="hidden md:inline-flex" @click="preview.close()" />
          </div>
        </header>

        <div class="min-h-0 flex-1 overflow-auto p-4 md:p-6">
          <div v-if="loading" class="space-y-2">
            <USkeleton class="h-4 w-2/3 rounded-lg" />
            <USkeleton class="h-4 w-full rounded-lg" />
            <USkeleton class="h-4 w-5/6 rounded-lg" />
          </div>
          <div v-else-if="errorText" class="rounded-lg bg-error/10 px-3 py-2 text-xs text-error">{{ errorText }}</div>
          <MarkdownContent
            v-else-if="resolvedKind === 'markdown'"
            :content="textContent"
            placeholder="（空文档）"
            class="mx-auto max-w-3xl"
            @navigate-task="handleNavigateTask"
          />
          <pre
            v-else-if="resolvedKind === 'json' || resolvedKind === 'text'"
            class="rounded-lg bg-elevated px-4 py-3 font-mono text-xs leading-relaxed text-default whitespace-pre-wrap break-words"
          ><code>{{ displayText }}</code></pre>
          <div v-else-if="resolvedKind === 'image' && imageUrl" class="flex h-full items-center justify-center">
            <img :src="imageUrl" :alt="resolvedName" class="max-h-full max-w-full rounded-lg object-contain">
          </div>
          <div v-else class="mx-auto mt-10 max-w-sm space-y-3 rounded-lg border border-default bg-elevated/40 p-5 text-center">
            <UIcon :name="kindMeta.icon" class="mx-auto size-8" :class="kindMeta.colorClass" />
            <div class="break-all text-sm font-medium text-default">{{ resolvedName }}</div>
            <div class="text-xs text-muted">{{ kindMeta.label }} · {{ formatFileSize(target.sizeBytes) }} · 暂不支持在线预览</div>
            <UButton color="primary" icon="i-lucide-download" label="下载文件" @click="download" />
          </div>
        </div>
      </section>
    </div>
  </Teleport>
</template>
