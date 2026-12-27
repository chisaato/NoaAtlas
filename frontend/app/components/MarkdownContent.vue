<script setup lang="ts">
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

const blobUrlMap = reactive<Record<string, string>>({})
const pendingBlobLoads = new Set<string>()
const linkError = ref<string | null>(null)

const blocks = computed(() => parseMarkdownBlocks(props.content))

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
          class="rounded-lg bg-elevated/80 px-3 py-2 font-mono text-xs text-default overflow-x-auto"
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
</template>
