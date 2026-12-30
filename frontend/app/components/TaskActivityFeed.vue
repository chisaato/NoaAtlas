<script setup lang="ts">
import type { TaskDetail } from '~/types/atlas'
import {
  formatActivitySummary,
  formatLocalTimestamp,
  formatRelativeTime,
  getCoAuthorLabel,
  hasActivityDetail,
  isCommentActivity
} from '~/utils/activityFormat'

const props = defineProps<{
  activities: TaskDetail['activities']
  projectId: string
  taskId: string
  detailPending: boolean
  onlineRestricted: boolean
  commentDraft: string
  hasMore?: boolean
  loadingMore?: boolean
  loadMoreError?: string | null
}>()

const emit = defineEmits<{
  'update:commentDraft': [value: string]
  submitComment: []
  navigateTask: [idOrKey: string]
  loadMore: []
}>()

const feedRootRef = ref<HTMLElement | null>(null)
let pendingScrollRestore: { el: HTMLElement; scrollTop: number } | null = null

function resolveScrollContainer(start: HTMLElement | null): HTMLElement | null {
  if (typeof document === 'undefined') return null
  const panelBody = start?.closest<HTMLElement>('[data-slot="body"]')
  if (panelBody) return panelBody
  return document.scrollingElement as HTMLElement | null
}

function handleLoadMoreClick() {
  if (props.loadingMore || props.onlineRestricted) return
  const scrollEl = resolveScrollContainer(feedRootRef.value)
  if (scrollEl) {
    pendingScrollRestore = { el: scrollEl, scrollTop: scrollEl.scrollTop }
  }
  emit('loadMore')
}

watch(
  () => props.activities.length,
  (nextLen, prevLen) => {
    if (!pendingScrollRestore) return
    if (nextLen > prevLen) {
      const target = pendingScrollRestore
      pendingScrollRestore = null
      void nextTick(() => {
        target.el.scrollTop = target.scrollTop
      })
    }
  }
)

watch(
  () => props.loadingMore,
  (loading) => {
    if (!loading && pendingScrollRestore) {
      const target = pendingScrollRestore
      pendingScrollRestore = null
      void nextTick(() => {
        target.el.scrollTop = target.scrollTop
      })
    }
  }
)

const filterOptions: Array<{ key: 'all' | 'comments' | 'events'; label: string }> = [
  { key: 'all', label: '全部' },
  { key: 'comments', label: '仅评论' },
  { key: 'events', label: '仅动态' }
]

const activityFilter = ref<'all' | 'comments' | 'events'>('all')
const commentEditorRef = ref<{ resetAfterSubmit: () => void; flushPendingContent?: () => string } | null>(null)

const filteredActivities = computed(() => {
  const list = props.activities.filter((a) => {
    if (activityFilter.value === 'comments') {
      return isCommentActivity(a) || hasActivityDetail(a)
    }
    if (activityFilter.value === 'events') {
      return !isCommentActivity(a)
    }
    return true
  })
  return list.map(act => ({
    act,
    coAuthorLabel: getCoAuthorLabel(act),
    isComment: isCommentActivity(act),
    hasDetail: hasActivityDetail(act),
    summary: formatActivitySummary(act),
    relativeTime: formatRelativeTime(act.createdAt),
    localTime: formatLocalTimestamp(act.createdAt)
  }))
})

function getActorInitial(name: string | null | undefined): string {
  const trimmed = (name || '').trim()
  return trimmed ? trimmed.slice(0, 1).toUpperCase() : '?'
}

function resetComposer(options?: { resetFilter?: boolean }) {
  commentEditorRef.value?.resetAfterSubmit()
  if (options?.resetFilter && activityFilter.value === 'events') {
    activityFilter.value = 'all'
  }
}

function flushCommentDraft(): string {
  return commentEditorRef.value?.flushPendingContent?.() ?? props.commentDraft
}

defineExpose({
  resetComposer,
  flushCommentDraft
})
</script>

<template>
  <div ref="feedRootRef" class="border-t border-default/60 pt-6 space-y-4" style="overflow-anchor: none" :aria-busy="detailPending ? 'true' : undefined">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <h3 class="text-sm font-semibold text-default">
        动态与评论
      </h3>

      <div class="inline-flex items-center gap-0.5 rounded-lg bg-muted/80 dark:bg-elevated/70 p-0.5 text-xs">
        <button
          v-for="opt in filterOptions"
          :key="opt.key"
          type="button"
          class="rounded-md px-2.5 py-1 font-medium transition-colors"
          :class="activityFilter === opt.key ? 'bg-white dark:bg-accented text-default shadow-xs' : 'text-muted hover:text-default'"
          @click="activityFilter = opt.key"
        >
          {{ opt.label }}
        </button>
      </div>
    </div>

    <div v-if="detailPending" class="space-y-2.5" aria-busy="true">
      <USkeleton class="h-16 w-full rounded-lg motion-reduce:animate-none" />
      <USkeleton class="h-14 w-11/12 rounded-lg motion-reduce:animate-none" />
    </div>

    <div v-else-if="filteredActivities.length > 0" class="space-y-3">
      <template v-for="entry in filteredActivities" :key="entry.act.id">
        <!-- 评论或含收口摘要的状态变更卡片：微圆角清晰分层，正文与头部左对齐避免二次缩进 -->
        <article
          v-if="entry.isComment || entry.hasDetail"
          class="rounded-lg border border-default bg-white dark:bg-elevated/75 px-3.5 py-3 sm:px-4 space-y-2"
        >
          <div class="flex flex-wrap items-center justify-between gap-2 text-xs">
            <div class="flex flex-wrap items-center gap-2 min-w-0">
              <span class="flex size-5 items-center justify-center rounded-full bg-primary/15 text-xs font-semibold text-primary shrink-0">
                {{ getActorInitial(entry.act.actorName) }}
              </span>
              <span class="font-medium text-default">{{ entry.act.actorName }}</span>
              <CoAuthorBadge v-if="entry.coAuthorLabel" :label="entry.coAuthorLabel" />
              <span v-if="!entry.isComment" class="text-muted">{{ entry.summary }}</span>
            </div>
            <span
              class="text-xs text-muted shrink-0 tabular-nums"
              :title="entry.localTime"
            >
              {{ entry.relativeTime }}
            </span>
          </div>

          <div>
            <MarkdownContent
              :content="entry.act.detailMd || ''"
              @navigate-task="emit('navigateTask', $event)"
            />
          </div>
        </article>

        <!-- 系统动态：轻圆点单行中文化时间线 -->
        <div
          v-else
          class="flex flex-wrap items-center gap-x-2 gap-y-1 py-0.5 text-xs text-muted"
        >
          <span class="size-1.5 rounded-full bg-slate-400/75 dark:bg-slate-500/80 shrink-0" />
          <span class="font-medium text-default/90">{{ entry.act.actorName }}</span>
          <CoAuthorBadge v-if="entry.coAuthorLabel" :label="entry.coAuthorLabel" />
          <span>{{ entry.summary }}</span>
          <span aria-hidden="true">·</span>
          <span
            class="tabular-nums"
            :title="entry.localTime"
          >
            {{ entry.relativeTime }}
          </span>
        </div>
      </template>

      <div v-if="hasMore && !detailPending" class="flex flex-wrap items-center justify-center gap-2 pt-2">
        <UButton
          type="button"
          size="xs"
          color="neutral"
          variant="soft"
          :loading="loadingMore"
          :disabled="onlineRestricted"
          :icon="loadMoreError ? 'i-lucide-rotate-cw' : 'i-lucide-history'"
          :label="onlineRestricted ? '需联网加载更早动态' : loadMoreError ? '重试加载更早动态' : '加载更早动态'"
          @click="handleLoadMoreClick"
        />
        <span v-if="loadMoreError" class="text-xs text-error">
          {{ loadMoreError }}
        </span>
      </div>
    </div>

    <!-- 统一 Slot 驱动的 Compact Markdown 评论编辑器 -->
    <LiveMarkdownEditor
      ref="commentEditorRef"
      :model-value="commentDraft"
      variant="compact"
      :project-id="projectId"
      :task-id="taskId"
      :upload-disabled="onlineRestricted"
      placeholder="发表评论… 支持 Markdown、#42 任务引用与粘贴图片"
      preview-placeholder="暂无可预览内容"
      @update:model-value="(val: string) => emit('update:commentDraft', val)"
      @submit-shortcut="emit('submitComment')"
      @navigate-task="emit('navigateTask', $event)"
    >
      <template #actions-right>
        <UButton
          type="button"
          size="xs"
          color="primary"
          icon="i-lucide-arrow-up"
          aria-label="发送评论"
          :disabled="!commentDraft.trim()"
          class="rounded-full"
          @click="emit('submitComment')"
        />
      </template>
    </LiveMarkdownEditor>
  </div>
</template>
