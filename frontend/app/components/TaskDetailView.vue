<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import {
  CATEGORY_META,
  PRIORITY_META,
  RESOLUTION_META,
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type CycleItem,
  type PrincipalItem,
  type ProjectItem,
  type TaskDetail,
  type TaskItem,
  type TaskLinkDirection,
  type TaskLinkTypeItem,
  type TaskPriority,
  type TaskResolution
} from '~/types/atlas'
import { isLocalTaskId } from '~/utils/offlineOutbox'
import {
  buildLinkOptionItems,
  buildTaskMarkdownLink,
  getLinkArrow,
  parseLinkOptionValue
} from '~/utils/taskLinks'
import {
  mergeTaskDetailWithDraft,
  readScrollPosition,
  readTaskDetailDraft,
  writeScrollPosition,
  writeTaskDetailDraft,
  type TaskDetailDirtyField
} from '~/utils/pagePersistence'

const props = withDefaults(defineProps<{
  task: TaskDetail
  backLabel: string
  projects: ProjectItem[]
  principals: PrincipalItem[]
  cycles: CycleItem[]
  linkCandidates: TaskItem[]
  linkTypes?: TaskLinkTypeItem[]
  saveState?: 'idle' | 'saving' | 'saved' | 'error'
  detailPending?: boolean
  serverResetSeq?: number
}>(), {
  linkTypes: () => [],
  saveState: 'idle',
  detailPending: false,
  serverResetSeq: 0
})

const emit = defineEmits<{
  back: []
  patch: [idOrKey: string, payload: Record<string, unknown>, done?: (ok: boolean) => void]
  delete: [idOrKey: string]
  comment: [idOrKey: string, contentMd: string]
  addChild: [parentId: string, projectId: string, title: string]
  addLink: [sourceKey: string, targetKey: string, options: { linkTypeKey: string; direction: TaskLinkDirection }, done: (ok: boolean) => void]
  removeLink: [sourceKey: string, targetKey: string, options: { linkTypeKey: string; direction: TaskLinkDirection }]
  toggleCycle: [cycleId: string, taskKey: string, attached: boolean]
  navigateTask: [idOrKey: string]
}>()

const toast = useToast()
const cache = useAtlasCache()

const isOnline = ref(typeof navigator === 'undefined' ? true : navigator.onLine)
const onlineRestricted = computed(() => !isOnline.value || props.task.id.startsWith('local-'))

function handleNetworkChange() {
  if (typeof navigator !== 'undefined') {
    isOnline.value = navigator.onLine
  }
}

watch(
  () => props.serverResetSeq,
  (nextSeq, prevSeq) => {
    if (!nextSeq || nextSeq === prevSeq) return
    dirtyFields.value = new Set()
    titleDraft.value = props.task.title
    descDraft.value = props.task.descriptionMd ?? ''
    const ns = cache.resolveNamespace()
    if (ns && props.task.id) {
      clearTaskDetailDraft(ns.userId, ns.workspaceId, props.task.id)
    }
  }
)

const scrollContainerRef = ref<HTMLElement | null>(null)
const titleDraft = ref('')
const titleSaving = ref(false)
const descDraft = ref('')
const shortKeyDraft = ref('')
const commentDraft = ref('')
const childTitleDraft = ref('')
const dirtyFields = ref<Set<TaskDetailDirtyField>>(new Set())
const currentLoadedTaskId = ref<string | null>(null)
const linkTargetKey = ref('')
const linkOptionValue = ref('blocks:Outward')
const linkSubmitting = ref(false)
const deleteModalOpen = ref(false)
const cancelDeleteBtnRef = ref<{ $el?: HTMLElement } | HTMLElement | null>(null)

function persistDetailDraft() {
  const ns = cache.resolveNamespace()
  const taskId = props.task.id
  if (!ns || !taskId) return
  writeTaskDetailDraft(ns.userId, ns.workspaceId, taskId, {
    title: titleDraft.value,
    descriptionMd: descDraft.value,
    comment: commentDraft.value,
    childTitle: childTitleDraft.value,
    dirtyFields: Array.from(dirtyFields.value),
    updatedAt: Date.now()
  })
}

function setFieldDirty(field: TaskDetailDirtyField, dirty: boolean) {
  const next = new Set(dirtyFields.value)
  if (dirty) {
    next.add(field)
  } else {
    next.delete(field)
  }
  dirtyFields.value = next
  persistDetailDraft()
}

function handleTitleInput() {
  setFieldDirty('title', titleDraft.value !== props.task.title)
}

function handleDescriptionUpdate(val: string) {
  setFieldDirty('description', val !== (props.task.descriptionMd ?? ''))
}

function handleCommentInput() {
  setFieldDirty('comment', commentDraft.value.length > 0)
}

function handleChildTitleInput() {
  setFieldDirty('childTitle', childTitleDraft.value.length > 0)
}

function focusCancelDelete(e: Event) {
  e.preventDefault()
  nextTick(() => {
    const raw = cancelDeleteBtnRef.value
    const el = raw && '$el' in raw ? raw.$el : raw
    if (el instanceof HTMLElement) {
      el.focus()
    }
  })
}

watch(
  () => props.task,
  (t) => {
    const ns = cache.resolveNamespace()
    const isTaskSwitch = currentLoadedTaskId.value !== t.id
    if (isTaskSwitch) {
      currentLoadedTaskId.value = t.id
      const saved = ns ? readTaskDetailDraft(ns.userId, ns.workspaceId, t.id) : null
      const merged = mergeTaskDetailWithDraft(t, saved)
      titleDraft.value = merged.title
      descDraft.value = merged.descriptionMd
      commentDraft.value = merged.comment
      childTitleDraft.value = merged.childTitle
      dirtyFields.value = new Set(merged.dirtyFields)
      shortKeyDraft.value = t.shortKey ?? ''
      titleSaving.value = false
      deleteModalOpen.value = false
      if (ns) {
        const scrollPos = readScrollPosition(ns.userId, ns.workspaceId, `task:${t.id}`)
        if (scrollPos) {
          void nextTick(() => {
            if (scrollContainerRef.value) {
              scrollContainerRef.value.scrollTop = scrollPos.top
            }
          })
        }
      }
      return
    }

    // 同一任务 SWR 回源刷新：绝不覆盖处于 dirty 状态的本地草稿
    if (!dirtyFields.value.has('title')) {
      titleDraft.value = t.title
    }
    if (!dirtyFields.value.has('description')) {
      descDraft.value = t.descriptionMd ?? ''
    }
    shortKeyDraft.value = t.shortKey ?? ''
    titleSaving.value = false
  },
  { immediate: true }
)

onMounted(() => {
  if (typeof window !== 'undefined') {
    window.addEventListener('online', handleNetworkChange)
    window.addEventListener('offline', handleNetworkChange)
  }
})

onBeforeUnmount(() => {
  if (typeof window !== 'undefined') {
    window.removeEventListener('online', handleNetworkChange)
    window.removeEventListener('offline', handleNetworkChange)
  }
  const ns = cache.resolveNamespace()
  if (ns && scrollContainerRef.value && props.task.id) {
    writeScrollPosition(ns.userId, ns.workspaceId, `task:${props.task.id}`, {
      top: scrollContainerRef.value.scrollTop,
      left: scrollContainerRef.value.scrollLeft
    })
  }
})

const currentProject = computed(() =>
  props.projects.find(p => p.id === props.task.projectId)
)

const workflowStates = computed(() =>
  currentProject.value?.effectiveWorkflow.states ?? []
)

const stateItems = computed(() =>
  workflowStates.value.map(s => ({ label: s.name, value: s.id }))
)

const currentStateColor = computed(() =>
  workflowStates.value.find(s => s.id === props.task.stateId)?.color
  ?? props.task.stateColor
  ?? '#64748b'
)

const priorityItems = (['Urgent', 'High', 'Medium', 'Low', 'None'] as TaskPriority[]).map(p => ({
  label: PRIORITY_META[p].label,
  value: p,
  icon: PRIORITY_META[p].icon
}))

const resolutionItems = (['None', 'Completed', 'Canceled', 'NotPlanned', 'Duplicate'] as TaskResolution[]).map(r => ({
  label: RESOLUTION_META[r].label,
  value: r
}))

const projectItems = computed(() =>
  props.projects.map(p => ({
    label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
    value: p.id
  }))
)

const assigneeItems = computed(() => [
  { label: '未指派', value: '__NONE__' },
  ...props.principals.map(p => ({
    label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
    value: p.id
  }))
])

const linkableTaskItems = computed(() =>
  props.linkCandidates
    .filter(t => t.id !== props.task.id)
    .map(t => ({
      label: `${t.displayKey} · ${t.title}`,
      value: t.displayKey
    }))
)

const linkOptionItems = computed(() => {
  const fromServer = buildLinkOptionItems(props.linkTypes)
  if (fromServer.length > 0) return fromServer
  return [
    { label: '阻塞', value: 'blocks:Outward', linkTypeKey: 'blocks', direction: 'Outward' as const, semantics: 'Blocking' as const, color: '#f59e0b' },
    { label: '依赖于（被阻塞）', value: 'blocks:Inward', linkTypeKey: 'blocks', direction: 'Inward' as const, semantics: 'Blocking' as const, color: '#f59e0b' },
    { label: '先于（前置）', value: 'precedes:Outward', linkTypeKey: 'precedes', direction: 'Outward' as const, semantics: 'Directed' as const, color: '#3b82f6' },
    { label: '后于（后续）', value: 'precedes:Inward', linkTypeKey: 'precedes', direction: 'Inward' as const, semantics: 'Directed' as const, color: '#3b82f6' },
    { label: '关联', value: 'relates_to:Symmetric', linkTypeKey: 'relates_to', direction: 'Symmetric' as const, semantics: 'Symmetric' as const, color: '#64748b' },
    { label: '重复于', value: 'duplicates:Outward', linkTypeKey: 'duplicates', direction: 'Outward' as const, semantics: 'Duplicate' as const, color: '#8b5cf6' },
    { label: '被重复', value: 'duplicates:Inward', linkTypeKey: 'duplicates', direction: 'Inward' as const, semantics: 'Duplicate' as const, color: '#8b5cf6' }
  ]
})

watch(
  linkOptionItems,
  (items) => {
    if (items.length > 0 && !items.some(i => i.value === linkOptionValue.value)) {
      linkOptionValue.value = items[0]!.value
    }
  },
  { immediate: true }
)

const shortKeyDirty = computed(() => {
  const next = shortKeyDraft.value.trim().toUpperCase()
  return Boolean(next) && next !== (props.task.shortKey ?? '')
})

const saveStatusText = computed(() => {
  if (props.saveState === 'saving') return '保存中…'
  if (props.saveState === 'saved') return '已保存'
  if (props.saveState === 'error') return '保存失败'
  return ''
})

const primaryTaskKey = computed(() => props.task.shortKey || `#${props.task.number}`)

const moreMenuItems = computed<DropdownMenuItem[][]>(() => [
  [
    {
      label: '复制任务链接',
      icon: 'i-lucide-link',
      onSelect: () => { void copyTaskLink() }
    },
    {
      label: '复制任务 ID',
      icon: 'i-lucide-hash',
      onSelect: () => { void copyTaskId() }
    },
    {
      label: '复制 Markdown 链接',
      icon: 'i-lucide-file-text',
      onSelect: () => { void copyTaskMarkdown() }
    }
  ],
  [
    {
      label: props.task.stateCategory === 'Closed' ? '重新打开任务' : '标记任务已完成',
      icon: props.task.stateCategory === 'Closed' ? 'i-lucide-rotate-ccw' : 'i-lucide-check-circle-2',
      onSelect: () => {
        emit('patch', props.task.id, {
          targetCategory: props.task.stateCategory === 'Closed' ? 'Open' : 'Closed'
        })
      }
    }
  ],
  [
    {
      label: onlineRestricted.value ? '删除任务（需联网操作）' : '删除任务',
      icon: 'i-lucide-trash-2',
      color: 'error',
      disabled: onlineRestricted.value,
      onSelect: () => {
        if (onlineRestricted.value) return
        deleteModalOpen.value = true
      }
    }
  ]
])

// 标题保存统一走 blur，Enter 仅触发失焦，规避 Enter + blur 重复提交与中文 IME 误触发
function saveTitle() {
  if (titleSaving.value) return
  const next = titleDraft.value.trim()
  if (next && next !== props.task.title) {
    titleSaving.value = true
    emit('patch', props.task.id, { title: next }, (ok: boolean) => {
      titleSaving.value = false
      if (ok) {
        setFieldDirty('title', false)
      }
    })
  } else {
    setFieldDirty('title', false)
  }
}

function onTitleKeydown(e: KeyboardEvent) {
  if (e.isComposing || e.keyCode === 229) return
  e.preventDefault()
  const target = e.target as HTMLInputElement | null
  target?.blur()
}

function saveShortKey() {
  const next = shortKeyDraft.value.trim().toUpperCase()
  if (next && next !== (props.task.shortKey ?? '')) {
    emit('patch', props.task.id, { newShortKey: next })
  }
}

function saveDescription(val: string) {
  if (val !== (props.task.descriptionMd ?? '')) {
    emit('patch', props.task.id, { descriptionMd: val }, (ok: boolean) => {
      if (ok) {
        setFieldDirty('description', false)
      }
    })
  } else {
    setFieldDirty('description', false)
  }
}

function submitChild() {
  if (!childTitleDraft.value.trim()) return
  emit('addChild', props.task.id, props.task.projectId, childTitleDraft.value.trim())
  childTitleDraft.value = ''
  setFieldDirty('childTitle', false)
}

function submitLink() {
  if (!linkTargetKey.value || linkSubmitting.value) return
  linkSubmitting.value = true
  const parsed = parseLinkOptionValue(linkOptionValue.value)
  emit('addLink', props.task.id, linkTargetKey.value, parsed, (ok: boolean) => {
    linkSubmitting.value = false
    if (ok) {
      linkTargetKey.value = ''
    }
  })
}

function submitComment() {
  if (!commentDraft.value.trim()) return
  emit('comment', props.task.id, commentDraft.value.trim())
  commentDraft.value = ''
  setFieldDirty('comment', false)
}

async function writeClipboard(text: string, title: string, description?: string) {
  if (typeof window === 'undefined' || !navigator.clipboard) return
  try {
    await navigator.clipboard.writeText(text)
    toast.add({ title, description, color: 'neutral' })
  } catch {
    toast.add({ title: '复制失败', color: 'error' })
  }
}

async function copyTaskLink() {
  if (typeof window === 'undefined') return
  const url = `${window.location.origin}/tasks/${encodeURIComponent(getTaskRouteKey(props.task))}`
  await writeClipboard(url, '已复制任务链接', getTaskRouteKey(props.task))
}

async function copyTaskId() {
  await writeClipboard(primaryTaskKey.value, '已复制任务 ID', primaryTaskKey.value)
}

async function copyTaskMarkdown() {
  if (typeof window === 'undefined') return
  const md = buildTaskMarkdownLink(props.task, window.location.origin)
  await writeClipboard(md, '已复制 Markdown 链接', primaryTaskKey.value)
}

function confirmDeleteTask() {
  deleteModalOpen.value = false
  emit('delete', props.task.id)
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col bg-default">
    <!-- 顶部面包屑与轻量操作栏（右上角仅保留保存态提示与更多菜单） -->
    <div class="sticky top-0 z-10 shrink-0 border-b border-default bg-default/90 pt-safe backdrop-blur-sm">
      <div class="flex h-12 items-center justify-between gap-2 px-3 sm:gap-3 sm:px-4">
        <div class="flex items-center gap-1.5 sm:gap-2 min-w-0">
          <UDashboardSidebarToggle class="lg:hidden shrink-0" />
          <UDashboardSidebarCollapse class="hidden lg:flex shrink-0" />
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-arrow-left"
            :aria-label="backLabel"
            class="shrink-0"
            @click="emit('back')"
          >
            <span class="hidden sm:inline max-w-36 truncate">{{ backLabel }}</span>
          </UButton>
          <span class="text-sm text-muted shrink-0">/</span>
          <div class="flex items-center gap-1 min-w-0">
            <span class="font-mono text-sm text-muted truncate tabular-nums">
              {{ isLocalTaskId(task.id) ? '待同步' : `#${task.number}` }}
            </span>
            <UBadge
              v-if="isLocalTaskId(task.id)"
              color="warning"
              variant="subtle"
              size="xs"
              class="shrink-0"
            >
              本地暂存
            </UBadge>
            <span v-if="task.shortKey" class="font-mono text-sm font-semibold text-primary truncate">
              {{ task.shortKey }}
            </span>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-link"
              aria-label="复制任务链接"
              class="shrink-0 text-muted hover:text-default"
              @click="copyTaskLink"
            />
          </div>
          <UBadge
            v-if="task.aliases.length > 1"
            color="neutral"
            variant="outline"
            size="sm"
            class="hidden md:inline-flex shrink-0 font-mono"
          >
            别名 {{ task.aliases.join(', ') }}
          </UBadge>
        </div>

        <div class="flex items-center gap-2 shrink-0">
          <span
            v-if="saveStatusText"
            class="text-xs tabular-nums transition-opacity"
            :class="saveState === 'error' ? 'text-error' : 'text-muted'"
          >
            {{ saveStatusText }}
          </span>

          <UDropdownMenu :items="moreMenuItems" :content="{ align: 'end' }">
            <UButton
              size="sm"
              color="neutral"
              variant="ghost"
              icon="i-lucide-ellipsis"
              aria-label="更多操作"
            />
          </UDropdownMenu>
        </div>
      </div>
    </div>

    <!-- Linear 风格居中无缝画布 -->
    <div ref="scrollContainerRef" class="flex-1 min-h-0 overflow-y-auto pb-safe-4">
      <div class="mx-auto w-full max-w-5xl px-4 py-5 sm:px-6 sm:py-8 lg:px-10 lg:py-10">
        <div class="flex flex-col lg:flex-row lg:items-start gap-8 lg:gap-12 xl:gap-16">
          <!-- 左侧正文与协作流 -->
          <div class="flex-1 min-w-0 divide-y divide-default/70">
            <div class="pb-7 space-y-5">
              <input
                v-model="titleDraft"
                type="text"
                class="w-full bg-transparent text-2xl sm:text-[26px] font-semibold leading-snug tracking-tight text-default focus:outline-none border-b border-transparent focus:border-primary pb-1"
                @input="handleTitleInput"
                @blur="saveTitle"
                @keydown.enter="onTitleKeydown"
              >

              <LiveMarkdownEditor
                v-model="descDraft"
                :project-id="task.projectId"
                :task-id="task.id"
                @update:model-value="handleDescriptionUpdate"
                @save="saveDescription"
                @navigate-task="emit('navigateTask', $event)"
              />
            </div>

            <!-- WBS 子任务 -->
            <div class="py-6 space-y-3" :aria-busy="detailPending ? 'true' : undefined">
              <h3 class="text-xs font-medium text-muted">
                子任务 ({{ detailPending ? '…' : task.children.length }})
              </h3>

              <div v-if="detailPending" class="space-y-2" aria-busy="true">
                <USkeleton class="h-10 w-full rounded-lg motion-reduce:animate-none" />
                <USkeleton class="h-10 w-4/5 rounded-lg motion-reduce:animate-none" />
              </div>

              <div v-else-if="task.children.length > 0" class="rounded-lg border border-default/80 divide-y divide-default/80 overflow-hidden">
                <button
                  v-for="child in task.children"
                  :key="child.id"
                  type="button"
                  class="flex w-full items-center gap-3 px-3.5 py-2.5 text-left text-sm hover:bg-elevated/50 transition-colors"
                  @click="emit('navigateTask', getTaskRouteKey(child))"
                >
                  <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: child.stateColor }" />
                  <span class="font-mono text-xs text-muted shrink-0 tabular-nums">{{ child.displayKey }}</span>
                  <span class="flex-1 truncate text-default">{{ child.title }}</span>
                  <UBadge :color="CATEGORY_META[child.stateCategory].color" variant="subtle" size="sm">
                    {{ child.stateName }}
                  </UBadge>
                </button>
              </div>

              <form class="flex items-center gap-2" @submit.prevent="submitChild">
                <UInput
                  v-model="childTitleDraft"
                  size="sm"
                  placeholder="新增子任务标题，回车拆解..."
                  class="flex-1"
                  :ui="{ base: 'text-base sm:text-sm' }"
                  @update:model-value="handleChildTitleInput"
                />
                <UButton
                  type="submit"
                  size="sm"
                  color="neutral"
                  variant="soft"
                  label="添加子任务"
                  class="shrink-0"
                  :disabled="!childTitleDraft.trim()"
                />
              </form>
            </div>

            <!-- DAG 依赖与方向化关联 -->
            <div class="py-6 space-y-3" :aria-busy="detailPending ? 'true' : undefined">
              <h3 class="text-xs font-medium text-muted">
                依赖与关联 ({{ detailPending ? '…' : task.links.length }})
              </h3>

              <div v-if="detailPending" class="space-y-2" aria-busy="true">
                <USkeleton class="h-10 w-full rounded-lg motion-reduce:animate-none" />
              </div>

              <div v-else-if="task.links.length > 0" class="rounded-lg border border-default/80 divide-y divide-default/80 overflow-hidden">
                <div
                  v-for="(link, idx) in task.links"
                  :key="`${link.sourceTaskId}-${link.targetTaskId}-${link.linkTypeKey}-${idx}`"
                  class="flex items-center justify-between gap-3 px-3.5 py-2.5 text-sm"
                >
                  <div class="flex items-center gap-2.5 min-w-0">
                    <span
                      class="inline-flex items-center gap-1.5 rounded-md border border-default bg-elevated/60 px-2 py-0.5 text-xs font-medium text-default shrink-0"
                    >
                      <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: link.color || '#64748b' }" />
                      {{ link.perspectiveLabel }}
                    </span>
                    <span class="text-xs text-muted shrink-0" aria-hidden="true">{{ getLinkArrow(link.direction) }}</span>
                    <UIcon
                      v-if="link.counterpartCategory && CATEGORY_META[link.counterpartCategory]"
                      :name="CATEGORY_META[link.counterpartCategory].icon"
                      :title="CATEGORY_META[link.counterpartCategory].label"
                      :aria-label="CATEGORY_META[link.counterpartCategory].label"
                      class="size-3.5 shrink-0"
                      :class="{
                        'text-success': link.counterpartCategory === 'Closed',
                        'text-warning': link.counterpartCategory === 'Active',
                        'text-info': link.counterpartCategory === 'Open'
                      }"
                    />
                    <button
                      type="button"
                      class="font-mono text-[13px] text-primary hover:underline truncate text-left"
                      :class="link.counterpartCategory === 'Closed' ? 'opacity-70' : ''"
                      @click="emit('navigateTask', normalizeTaskRouteParam(link.counterpartKey || (link.sourceTaskId === task.id ? link.targetKey : link.sourceKey)))"
                    >
                      {{ link.counterpartKey || (link.sourceTaskId === task.id ? link.targetKey : link.sourceKey) }}
                      <span class="font-sans text-default"> · {{ link.counterpartTitle || (link.sourceTaskId === task.id ? link.targetTitle : link.sourceTitle) }}</span>
                    </button>
                  </div>

                  <UButton
                    size="sm"
                    color="neutral"
                    variant="ghost"
                    icon="i-lucide-unlink"
                    :disabled="onlineRestricted"
                    :title="onlineRestricted ? '需联网操作' : '移除关联'"
                    aria-label="移除关联"
                    @click="emit('removeLink', task.id, link.counterpartTaskId || (link.sourceTaskId === task.id ? link.targetTaskId : link.sourceTaskId), { linkTypeKey: link.linkTypeKey, direction: link.direction })"
                  />
                </div>
              </div>

              <form class="flex flex-col sm:flex-row sm:flex-wrap sm:items-center gap-2" @submit.prevent="submitLink">
                <USelect
                  v-model="linkOptionValue"
                  :items="linkOptionItems"
                  size="sm"
                  class="w-full sm:w-44"
                  :disabled="onlineRestricted"
                  aria-label="关联关系与方向"
                />
                <USelect
                  v-model="linkTargetKey"
                  :items="linkableTaskItems"
                  placeholder="选择目标任务"
                  size="sm"
                  class="w-full sm:flex-1 sm:min-w-48"
                  :disabled="onlineRestricted"
                />
                <UButton
                  type="submit"
                  size="sm"
                  color="neutral"
                  variant="soft"
                  :label="onlineRestricted ? '需联网操作' : '建立关联'"
                  class="w-full sm:w-auto justify-center"
                  :loading="linkSubmitting"
                  :disabled="onlineRestricted || !linkTargetKey"
                />
              </form>
            </div>

            <!-- 动态与评论 -->
            <div class="pt-6 space-y-3" :aria-busy="detailPending ? 'true' : undefined">
              <h3 class="text-xs font-medium text-muted">
                动态与评论 ({{ detailPending ? '…' : task.activities.length }})
              </h3>

              <div v-if="detailPending" class="space-y-2.5" aria-busy="true">
                <USkeleton class="h-16 w-full rounded-lg motion-reduce:animate-none" />
                <USkeleton class="h-14 w-11/12 rounded-lg motion-reduce:animate-none" />
              </div>

              <div v-else-if="task.activities.length > 0" class="space-y-2.5">
                <div
                  v-for="act in task.activities"
                  :key="act.id"
                  class="rounded-lg border border-default/70 bg-elevated/25 px-4 py-3 text-sm space-y-1.5"
                >
                  <div class="flex items-center justify-between gap-2 text-xs text-muted">
                    <div class="flex items-center gap-1.5 min-w-0">
                      <span class="font-medium text-default">{{ act.actorName }}</span>
                      <UBadge v-if="act.actorKind === 'Agent'" color="primary" variant="subtle" size="sm">Agent</UBadge>
                      <span>{{ act.action }}</span>
                      <span v-if="act.field" class="font-mono text-xs">({{ act.field }}: {{ act.oldValue || '空' }} → {{ act.newValue || '空' }})</span>
                    </div>
                    <span class="font-mono text-xs shrink-0 tabular-nums">{{ act.createdAt.slice(0, 16).replace('T', ' ') }}</span>
                  </div>
                  <p v-if="act.detailMd" class="whitespace-pre-wrap text-sm text-default leading-relaxed">
                    {{ act.detailMd }}
                  </p>
                </div>
              </div>

              <form class="space-y-2.5" @submit.prevent="submitComment">
                <UTextarea
                  v-model="commentDraft"
                  :rows="3"
                  placeholder="记录进展或上下文..."
                  class="w-full"
                  :ui="{ base: 'text-base sm:text-sm' }"
                  @update:model-value="handleCommentInput"
                />
                <div class="flex justify-end">
                  <UButton type="submit" size="sm" color="primary" label="发表评论" :disabled="!commentDraft.trim()" />
                </div>
              </form>
            </div>
          </div>

          <!-- 右侧内联 Properties 列 -->
          <aside class="w-full lg:w-64 shrink-0 lg:sticky lg:top-8 space-y-4 border-t border-default/70 pt-6 lg:border-t-0 lg:pt-1">
            <div class="text-xs font-medium text-muted px-1">
              属性
            </div>

            <div class="space-y-1.5">
              <!-- 状态（唯一显式主完成/状态流转入口） -->
              <div class="flex items-center gap-2">
                <span class="w-14 shrink-0 text-xs text-muted px-1">状态</span>
                <div class="flex-1 min-w-0 flex items-center gap-1.5">
                  <span class="size-2 rounded-full shrink-0 ml-1" :style="{ backgroundColor: currentStateColor }" />
                  <USelect
                    v-if="workflowStates.length > 0"
                    :model-value="task.stateId"
                    :items="stateItems"
                    size="sm"
                    variant="ghost"
                    class="flex-1 min-w-0"
                    @update:model-value="(val: string) => emit('patch', task.id, { stateId: val })"
                  />
                  <span v-else class="text-xs text-muted px-2">{{ task.stateName || '未配置' }}</span>
                </div>
              </div>

              <!-- 优先级 -->
              <div class="flex items-center gap-2">
                <span class="w-14 shrink-0 text-xs text-muted px-1">优先级</span>
                <div class="flex-1 min-w-0 flex items-center gap-1.5">
                  <UIcon
                    :name="PRIORITY_META[task.priority].icon"
                    class="size-3.5 shrink-0 ml-0.5"
                    :class="{
                      'text-error': task.priority === 'Urgent',
                      'text-warning': task.priority === 'High',
                      'text-info': task.priority === 'Medium',
                      'text-muted': task.priority === 'Low' || task.priority === 'None'
                    }"
                  />
                  <USelect
                    :model-value="task.priority"
                    :items="priorityItems"
                    size="sm"
                    variant="ghost"
                    class="flex-1 min-w-0"
                    @update:model-value="(val: TaskPriority) => emit('patch', task.id, { priority: val })"
                  />
                </div>
              </div>

              <!-- 负责人 -->
              <div class="flex items-center gap-2">
                <span class="w-14 shrink-0 text-xs text-muted px-1">负责人</span>
                <div class="flex-1 min-w-0 flex items-center gap-1.5">
                  <UIcon name="i-lucide-user" class="size-3.5 shrink-0 ml-0.5 text-muted" />
                  <USelect
                    :model-value="task.assigneePrincipalId ?? '__NONE__'"
                    :items="assigneeItems"
                    size="sm"
                    variant="ghost"
                    class="flex-1 min-w-0"
                    @update:model-value="(val: string) => val === '__NONE__' ? emit('patch', task.id, { clearAssignee: true }) : emit('patch', task.id, { assigneePrincipalId: val })"
                  />
                </div>
              </div>

              <!-- 所属项目 -->
              <div class="flex items-center gap-2">
                <span class="w-14 shrink-0 text-xs text-muted px-1">项目</span>
                <div class="flex-1 min-w-0 flex items-center gap-1.5">
                  <UIcon name="i-lucide-box" class="size-3.5 shrink-0 ml-0.5 text-muted" />
                  <USelect
                    :model-value="task.projectId"
                    :items="projectItems"
                    size="sm"
                    variant="ghost"
                    class="flex-1 min-w-0"
                    @update:model-value="(val: string) => val !== task.projectId && emit('patch', task.id, { moveToProjectId: val })"
                  />
                </div>
              </div>

              <!-- 完结原因（仅已结束时显示） -->
              <div v-if="task.stateCategory === 'Closed'" class="flex items-center gap-2">
                <span class="w-14 shrink-0 text-xs text-muted px-1">完结</span>
                <div class="flex-1 min-w-0 flex items-center gap-1.5">
                  <UIcon name="i-lucide-check-circle-2" class="size-3.5 shrink-0 ml-0.5 text-success" />
                  <USelect
                    :model-value="task.resolution"
                    :items="resolutionItems"
                    size="sm"
                    variant="ghost"
                    class="flex-1 min-w-0"
                    @update:model-value="(val: TaskResolution) => emit('patch', task.id, { resolution: val })"
                  />
                </div>
              </div>

              <!-- 短 ID + 快捷复制 -->
              <div class="flex items-center gap-2 pt-1">
                <span class="w-14 shrink-0 text-xs text-muted px-1">短 ID</span>
                <div class="flex-1 min-w-0 flex items-center gap-1">
                  <UInput
                    v-model="shortKeyDraft"
                    size="sm"
                    variant="ghost"
                    placeholder="如 ENG-12"
                    class="flex-1 min-w-0 font-mono"
                    :ui="{ base: 'text-base sm:text-sm' }"
                    @keydown.enter.prevent="saveShortKey"
                  />
                  <UButton
                    v-if="shortKeyDirty"
                    size="xs"
                    color="primary"
                    variant="soft"
                    label="保存"
                    @click="saveShortKey"
                  />
                  <UButton
                    v-else
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    icon="i-lucide-copy"
                    aria-label="复制任务 ID"
                    @click="copyTaskId"
                  />
                </div>
              </div>
            </div>

            <!-- 所属 Cycle -->
            <div v-if="cycles.length > 0" class="border-t border-default/60 pt-4 space-y-2 px-1">
              <div class="text-xs font-medium text-muted">Cycles</div>
              <div class="flex flex-wrap gap-1.5">
                <UButton
                  v-for="c in cycles"
                  :key="c.id"
                  size="xs"
                  :color="task.cycleIds.includes(c.id) ? 'primary' : 'neutral'"
                  :variant="task.cycleIds.includes(c.id) ? 'soft' : 'outline'"
                  :icon="task.cycleIds.includes(c.id) ? 'i-lucide-check' : 'i-lucide-plus'"
                  :label="c.name"
                  @click="emit('toggleCycle', c.id, task.id, task.cycleIds.includes(c.id))"
                />
              </div>
            </div>
          </aside>
        </div>
      </div>
    </div>

    <!-- 删除任务二次确认弹窗（默认聚焦取消按钮） -->
    <UModal
      v-model:open="deleteModalOpen"
      title="删除任务"
      :content="{ onOpenAutoFocus: focusCancelDelete }"
    >
      <template #body>
        <p class="text-sm text-default leading-relaxed">
          确认删除任务 <span class="font-mono font-semibold">{{ primaryTaskKey }}</span>？该操作不可恢复。
        </p>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton
            ref="cancelDeleteBtnRef"
            color="neutral"
            variant="ghost"
            label="取消"
            @click="deleteModalOpen = false"
          />
          <UButton
            color="error"
            label="确认删除"
            @click="confirmDeleteTask"
          />
        </div>
      </template>
    </UModal>
  </div>
</template>
