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
  getAllowedTargetStates,
  resolveFullWorkflowForProject
} from '~/utils/workflowTransitions'
import { buildAssigneeSelectItems } from '~/utils/propertySelectors'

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
const ws = useAtlasWorkspace()
const descEditorRef = ref<{ resetAfterSubmit: () => void; flushPendingContent?: () => string } | null>(null)
const activityFeedRef = ref<{ resetComposer: (options?: { resetFilter?: boolean }) => void; flushCommentDraft?: () => string } | null>(null)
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
  if (projectId === props.task.projectId || movingProject.value) return
  movingProject.value = true
  emit('patch', props.task.id, { moveToProjectId: projectId }, (ok: boolean) => {
    movingProject.value = false
    if (ok) {
      moveProjectModalOpen.value = false
    }
  })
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

const scrollContainerRef = ref<HTMLElement | null>(null)
const titleSaving = ref(false)
const linkTargetKey = ref('')
const linkOptionValue = ref('blocks:Outward')
const linkSubmitting = ref(false)
const moveProjectModalOpen = ref(false)
const movingProject = ref(false)
const deleteModalOpen = ref(false)
const cancelDeleteBtnRef = ref<{ $el?: HTMLElement } | HTMLElement | null>(null)

const {
  titleDraft,
  descDraft,
  shortKeyDraft,
  commentDraft,
  childTitleDraft,
  shortKeyDirty,
  setFieldDirty,
  captureScrollPosition
} = useTaskDetailDraft({
  task: toRef(props, 'task'),
  serverResetSeq: toRef(props, 'serverResetSeq'),
  scrollContainerRef,
  onTaskSwitch: ({ hasChildDraft }) => {
    titleSaving.value = false
    moveProjectModalOpen.value = false
    deleteModalOpen.value = false
    showAddLinkForm.value = false
    relationsCollapsed.value = false
    showAddChildForm.value = hasChildDraft
    void nextTick(() => {
      autoResizeTextarea(titleTextareaRef.value)
    })
  },
  onBeforeFlush: () => {
    if (titleTextareaRef.value && titleTextareaRef.value.value !== titleDraft.value) {
      titleDraft.value = titleTextareaRef.value.value
      setFieldDirty('title', titleDraft.value !== props.task.title)
    }
    const nextDesc = descEditorRef.value?.flushPendingContent?.()
    if (nextDesc !== undefined && nextDesc !== (props.task.descriptionMd ?? '')) {
      setFieldDirty('description', true)
    }
    const nextComment = activityFeedRef.value?.flushCommentDraft?.()
    if (nextComment !== undefined && nextComment.length > 0) {
      setFieldDirty('comment', true)
    }
  }
})

watch(() => props.task, () => {
  titleSaving.value = false
})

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
  captureScrollPosition()
})

const currentProject = computed(() =>
  props.projects.find(p => p.id === props.task.projectId)
)

const effectiveFullWorkflow = computed(() => {
  const wfId = currentProject.value?.effectiveWorkflowId ?? currentProject.value?.effectiveWorkflow.id
  return resolveFullWorkflowForProject(wfId, ws.meta.value.workflows)
})

const workflowStates = computed(() =>
  effectiveFullWorkflow.value?.states ?? currentProject.value?.effectiveWorkflow.states ?? []
)

// 严格流转模式下仅展示当前状态与合法目标状态
const allowedWorkflowStates = computed(() => {
  if (effectiveFullWorkflow.value) {
    return getAllowedTargetStates(effectiveFullWorkflow.value, props.task.stateId)
  }
  return workflowStates.value
})

const stateItems = computed(() =>
  allowedWorkflowStates.value.map(s => ({
    label: s.name,
    value: s.id,
    category: s.category,
    color: s.color
  }))
)

const currentStateColor = computed(() =>
  workflowStates.value.find(s => s.id === props.task.stateId)?.color
  ?? props.task.stateColor
  ?? '#64748b'
)

const priorityItems = (['Urgent', 'High', 'Medium', 'Low', 'None'] as TaskPriority[]).map(p => ({
  label: PRIORITY_META[p].label,
  value: p
}))

const resolutionItems = (['None', 'Completed', 'Canceled', 'NotPlanned', 'Duplicate'] as TaskResolution[]).map(r => ({
  label: RESOLUTION_META[r].label,
  value: r
}))

const currentProjectName = computed(() =>
  currentProject.value?.name || props.task.projectName || '未知项目'
)

const hasOtherProjects = computed(() =>
  props.projects.some(p => p.id !== props.task.projectId)
)

const assigneeItems = computed(() =>
  buildAssigneeSelectItems(props.principals, ws.meta.value.me?.principalId)
)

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
    },
    {
      label: onlineRestricted.value
        ? '迁移到其他项目…（需联网操作）'
        : hasOtherProjects.value
          ? '迁移到其他项目…'
          : '迁移到其他项目…（暂无其他项目）',
      icon: 'i-lucide-folder-input',
      disabled: onlineRestricted.value || !hasOtherProjects.value,
      onSelect: () => {
        if (onlineRestricted.value || !hasOtherProjects.value) return
        moveProjectModalOpen.value = true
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

// 跳转首页星图并以当前任务为 Focus 根节点
function openLinkedStarMap() {
  void navigateTo({ path: '/', query: { view: 'starmap', rootTask: getTaskRouteKey(props.task) } })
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
            <UButton
              v-if="!isLocalTaskId(task.id)"
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-orbit"
              aria-label="关联星图"
              class="shrink-0 text-muted hover:text-default"
              @click="openLinkedStarMap"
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
      <div class="mx-auto w-full max-w-6xl px-3.5 py-4 sm:px-5 sm:py-7 lg:px-8 lg:py-8">
        <div class="flex flex-col lg:flex-row lg:items-start gap-6 lg:gap-10 xl:gap-12">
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
              <TaskDetailMobilePills
                :task="task"
                :state-items="stateItems"
                :current-state-color="currentStateColor"
                :priority-items="priorityItems"
                :assignee-items="assigneeItems"
                @patch-state="patchState"
                @patch-priority="patchPriority"
                @patch-assignee="patchAssignee"
              />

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
                    size="sm"
                    color="neutral"
                    variant="ghost"
                    icon="i-lucide-list-tree"
                    label="子任务"
                    :ui="{ base: 'min-h-10 px-3 text-sm sm:min-h-0 sm:px-2 sm:py-1 sm:text-xs', leadingIcon: 'size-5 sm:size-4' }"
                    @mousedown.prevent
                    @click="openAddChildInline"
                  />
                  <UButton
                    size="sm"
                    color="neutral"
                    variant="ghost"
                    icon="i-lucide-link-2"
                    label="关联"
                    :ui="{ base: 'min-h-10 px-3 text-sm sm:min-h-0 sm:px-2 sm:py-1 sm:text-xs', leadingIcon: 'size-5 sm:size-4' }"
                    :disabled="onlineRestricted"
                    :title="onlineRestricted ? '需联网操作' : '建立依赖或关联'"
                    @mousedown.prevent
                    @click="openAddLinkInline"
                  />
                </template>
              </LiveMarkdownEditor>
              <TaskAttachmentsBar
                :task-id="task.id"
                :project-id="task.projectId"
                :disabled="onlineRestricted || isLocalTaskId(task.id)"
              />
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
          <TaskDetailSidebar
            v-model:short-key-draft="shortKeyDraft"
            :task="task"
            :cycles="cycles"
            :state-items="stateItems"
            :current-state-color="currentStateColor"
            :priority-items="priorityItems"
            :resolution-items="resolutionItems"
            :current-project-name="currentProjectName"
            :assignee-items="assigneeItems"
            :picker-labels="pickerLabels"
            :selected-label-ids="selectedLabelIds"
            :short-key-dirty="shortKeyDirty"
            :online-restricted="onlineRestricted"
            @patch-state="patchState"
            @patch-priority="patchPriority"
            @patch-assignee="patchAssignee"
            @patch-resolution="patchResolution"
            @patch-labels="patchLabels"
            @save-short-key="saveShortKey"
            @copy-task-id="copyTaskId"
            @toggle-cycle="(cid, tid, attached) => emit('toggleCycle', cid, tid, attached)"
          />
        </div>
      </div>
    </div>

    <!-- 独立项目迁移弹窗 -->
    <TaskMoveProjectModal
      v-model:open="moveProjectModalOpen"
      :current-project-id="task.projectId"
      :current-project-name="currentProjectName"
      :task-key="primaryTaskKey"
      :projects="projects"
      :submitting="movingProject"
      @confirm="patchProject"
    />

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
