<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import {
  PRIORITY_META,
  RESOLUTION_META,
  getTaskRouteKey,
  type CycleItem,
  type PrincipalItem,
  type ProjectItem,
  type TaskDetail,
  type TaskItem,
  type TaskLabelItem,
  type TaskLinkDirection,
  type TaskLinkTypeItem,
  type TaskPriority,
  type TaskResolution
} from '~/types/atlas'
import { isLocalTaskId } from '~/utils/offlineOutbox'
import {
  buildLinkOptionItems,
  buildTaskMarkdownLink,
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
  availableLabels?: TaskLabelItem[]
  saveState?: 'idle' | 'saving' | 'saved' | 'error'
  detailPending?: boolean
  serverResetSeq?: number
  loadingMoreActivities?: boolean
  loadMoreActivitiesError?: string | null
}>(), {
  linkTypes: () => [],
  availableLabels: () => [],
  saveState: 'idle',
  detailPending: false,
  serverResetSeq: 0,
  loadingMoreActivities: false,
  loadMoreActivitiesError: null
})

const emit = defineEmits<{
  back: []
  patch: [idOrKey: string, payload: Record<string, unknown>, done?: (ok: boolean) => void]
  delete: [idOrKey: string]
  comment: [idOrKey: string, contentMd: string, done?: (ok: boolean) => void]
  addChild: [parentId: string, projectId: string, title: string]
  addLink: [sourceKey: string, targetKey: string, options: { linkTypeKey: string; direction: TaskLinkDirection }, done: (ok: boolean) => void]
  removeLink: [sourceKey: string, targetKey: string, options: { linkTypeKey: string; direction: TaskLinkDirection }]
  toggleCycle: [cycleId: string, taskKey: string, attached: boolean]
  navigateTask: [idOrKey: string]
  loadMoreActivities: []
}>()

const toast = useToast()
const cache = useAtlasCache()
const descEditorRef = ref<{ resetAfterSubmit: () => void } | null>(null)
const activityFeedRef = ref<{ resetComposer: (options?: { resetFilter?: boolean }) => void } | null>(null)
const titleTextareaRef = ref<HTMLTextAreaElement | null>(null)
const relationsCollapsed = ref(false)
const showAddChildForm = ref(false)
const showAddLinkForm = ref(false)

function autoResizeTextarea(el: HTMLTextAreaElement | null) {
  if (!el) return
  el.style.height = 'auto'
  el.style.height = `${el.scrollHeight}px`
}

function patchState(stateId: string) {
  emit('patch', props.task.id, { stateId })
}

function patchPriority(priority: TaskPriority) {
  emit('patch', props.task.id, { priority })
}

function patchAssignee(val: string) {
  if (val === '__NONE__') {
    emit('patch', props.task.id, { clearAssignee: true })
  } else {
    emit('patch', props.task.id, { assigneePrincipalId: val })
  }
}

function patchProject(projectId: string) {
  if (projectId !== props.task.projectId) {
    emit('patch', props.task.id, { moveToProjectId: projectId })
  }
}

function patchResolution(resolution: TaskResolution) {
  emit('patch', props.task.id, { resolution })
}

const selectedLabelIds = computed(() =>
  (props.task.labels ?? []).map(l => l.id)
)

const pickerLabels = computed<TaskLabelItem[]>(() => {
  if (props.availableLabels.length > 0) return props.availableLabels
  return (props.task.labels ?? []).map(l => ({
    id: l.id,
    workspaceId: '',
    projectId: l.scope === 'project' ? props.task.projectId : null,
    name: l.name,
    color: l.color,
    description: null,
    groupKey: l.groupKey,
    groupName: l.groupName,
    sortOrder: 50,
    scope: l.scope,
    createdAt: '',
    updatedAt: ''
  }))
})

function patchLabels(labelIds: string[]) {
  emit('patch', props.task.id, { labelIds })
}

function openAddChildInline() {
  relationsCollapsed.value = false
  showAddChildForm.value = true
}

function openAddLinkInline() {
  relationsCollapsed.value = false
  showAddLinkForm.value = true
}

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
  autoResizeTextarea(titleTextareaRef.value)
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
      showAddLinkForm.value = false
      relationsCollapsed.value = false
      showAddChildForm.value = Boolean(childTitleDraft.value.trim())
      descEditorRef.value?.resetAfterSubmit()
      activityFeedRef.value?.resetComposer({ resetFilter: false })
      void nextTick(() => {
        autoResizeTextarea(titleTextareaRef.value)
      })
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
  const target = e.target as HTMLElement | null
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
  showAddChildForm.value = false
}

function submitLink() {
  if (!linkTargetKey.value || linkSubmitting.value) return
  linkSubmitting.value = true
  const parsed = parseLinkOptionValue(linkOptionValue.value)
  emit('addLink', props.task.id, linkTargetKey.value, parsed, (ok: boolean) => {
    linkSubmitting.value = false
    if (ok) {
      linkTargetKey.value = ''
      showAddLinkForm.value = false
    }
  })
}

function submitComment() {
  const content = commentDraft.value.trim()
  if (!content) return
  emit('comment', props.task.id, content, (ok: boolean) => {
    if (!ok) return
    commentDraft.value = ''
    setFieldDirty('comment', false)
    activityFeedRef.value?.resetComposer({ resetFilter: true })
  })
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
          <div class="flex-1 min-w-0 space-y-6">
            <!-- 标题 + 窄屏高频属性胶囊 + 无边框文档式正文 -->
            <div class="space-y-4">
              <textarea
                ref="titleTextareaRef"
                v-model="titleDraft"
                rows="1"
                class="w-full resize-none overflow-hidden bg-transparent text-2xl sm:text-[26px] font-semibold leading-snug tracking-tight text-default focus:outline-none rounded-lg -mx-1.5 px-1.5 py-0.5 hover:bg-elevated/35 focus:bg-elevated/45 transition-colors [field-sizing:content]"
                @input="handleTitleInput"
                @blur="saveTitle"
                @keydown.enter="onTitleKeydown"
              />

              <!-- 窄屏 / 移动端高频属性药丸行（宽屏自然隐藏，归位右侧固定属性列） -->
              <div class="flex flex-wrap items-center gap-1.5 lg:hidden">
                <div class="inline-flex items-center gap-1 rounded-full bg-muted/60 dark:bg-elevated/70 pl-2.5 pr-1 py-0.5">
                  <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: currentStateColor }" />
                  <USelect
                    v-if="workflowStates.length > 0"
                    :model-value="task.stateId"
                    :items="stateItems"
                    size="xs"
                    variant="none"
                    @update:model-value="patchState"
                  />
                  <span v-else class="text-xs text-muted px-1">{{ task.stateName || '未配置' }}</span>
                </div>

                <div class="inline-flex items-center gap-1 rounded-full bg-muted/60 dark:bg-elevated/70 pl-2.5 pr-1 py-0.5">
                  <TaskPriorityIcon :priority="task.priority" />
                  <USelect
                    :model-value="task.priority"
                    :items="priorityItems"
                    size="xs"
                    variant="none"
                    @update:model-value="patchPriority"
                  />
                </div>

                <div class="inline-flex items-center gap-1 rounded-full bg-muted/60 dark:bg-elevated/70 pl-2.5 pr-1 py-0.5">
                  <UIcon name="i-lucide-user" class="size-3.5 shrink-0 text-muted" />
                  <USelect
                    :model-value="task.assigneePrincipalId ?? '__NONE__'"
                    :items="assigneeItems"
                    size="xs"
                    variant="none"
                    @update:model-value="patchAssignee"
                  />
                </div>

                <div class="inline-flex items-center gap-1 rounded-full bg-muted/60 dark:bg-elevated/70 pl-2.5 pr-1 py-0.5">
                  <UIcon name="i-lucide-box" class="size-3.5 shrink-0 text-muted" />
                  <USelect
                    :model-value="task.projectId"
                    :items="projectItems"
                    size="xs"
                    variant="none"
                    @update:model-value="patchProject"
                  />
                </div>
              </div>

              <LiveMarkdownEditor
                ref="descEditorRef"
                v-model="descDraft"
                variant="document"
                :project-id="task.projectId"
                :task-id="task.id"
                :upload-disabled="onlineRestricted"
                :reset-seq="serverResetSeq"
                @update:model-value="handleDescriptionUpdate"
                @save="saveDescription"
                @navigate-task="emit('navigateTask', $event)"
              >
                <template #actions-left>
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    icon="i-lucide-list-tree"
                    label="子任务"
                    @mousedown.prevent
                    @click="openAddChildInline"
                  />
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    icon="i-lucide-link-2"
                    label="关联"
                    :disabled="onlineRestricted"
                    :title="onlineRestricted ? '需联网操作' : '建立依赖或关联'"
                    @mousedown.prevent
                    @click="openAddLinkInline"
                  />
                </template>
              </LiveMarkdownEditor>
            </div>

            <TaskDetailRelations
              v-model:child-title-draft="childTitleDraft"
              v-model:link-option-value="linkOptionValue"
              v-model:link-target-key="linkTargetKey"
              v-model:collapsed="relationsCollapsed"
              v-model:show-add-child-form="showAddChildForm"
              v-model:show-add-link-form="showAddLinkForm"
              :task="task"
              :detail-pending="detailPending"
              :online-restricted="onlineRestricted"
              :link-option-items="linkOptionItems"
              :linkable-task-items="linkableTaskItems"
              :link-submitting="linkSubmitting"
              @update:child-title-draft="handleChildTitleInput"
              @submit-child="submitChild"
              @submit-link="submitLink"
              @remove-link="(s, t, o) => emit('removeLink', s, t, o)"
              @navigate-task="emit('navigateTask', $event)"
            />

            <TaskActivityFeed
              ref="activityFeedRef"
              v-model:comment-draft="commentDraft"
              :activities="task.activities"
              :project-id="task.projectId"
              :task-id="task.id"
              :detail-pending="detailPending"
              :online-restricted="onlineRestricted"
              :has-more="task.activitiesHasMore"
              :loading-more="loadingMoreActivities"
              :load-more-error="loadMoreActivitiesError"
              @update:comment-draft="handleCommentInput"
              @submit-comment="submitComment"
              @navigate-task="emit('navigateTask', $event)"
              @load-more="emit('loadMoreActivities')"
            />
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
                    @update:model-value="patchState"
                  />
                  <span v-else class="text-xs text-muted px-2">{{ task.stateName || '未配置' }}</span>
                </div>
              </div>

              <!-- 优先级 -->
              <div class="flex items-center gap-2">
                <span class="w-14 shrink-0 text-xs text-muted px-1">优先级</span>
                <div class="flex-1 min-w-0 flex items-center gap-1.5">
                  <TaskPriorityIcon :priority="task.priority" class="ml-0.5" />
                  <USelect
                    :model-value="task.priority"
                    :items="priorityItems"
                    size="sm"
                    variant="ghost"
                    class="flex-1 min-w-0"
                    @update:model-value="patchPriority"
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
                    @update:model-value="patchAssignee"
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
                    @update:model-value="patchProject"
                  />
                </div>
              </div>

              <!-- 标签（支持工作区共享 + 项目专属 + 互斥组单选） -->
              <div class="flex items-start gap-2 pt-0.5">
                <span class="w-14 shrink-0 text-xs text-muted px-1 pt-1">标签</span>
                <div class="flex-1 min-w-0">
                  <TaskLabelPicker
                    :model-value="selectedLabelIds"
                    :labels="pickerLabels"
                    :disabled="onlineRestricted"
                    placeholder="添加标签"
                    @update:model-value="patchLabels"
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
                    @update:model-value="patchResolution"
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
