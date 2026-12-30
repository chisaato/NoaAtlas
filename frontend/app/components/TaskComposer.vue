<script setup lang="ts">
import { PRIORITY_META, type CycleItem, type ProjectItem, type TaskLabelItem, type TaskPriority } from '~/types/atlas'
import { PROPERTY_SELECT_UI } from '~/utils/propertySelectors'
import { COMPOSER_NONE_VALUE, isComposerSubmitShortcut } from '~/utils/taskComposer'
import type { CreateTaskPayload } from '~/composables/useTaskComposer'

const props = withDefaults(defineProps<{
  projects: ProjectItem[]
  cycles: CycleItem[]
  submitting?: boolean
  variant?: 'modal' | 'page'
  showExpand?: boolean
}>(), {
  variant: 'modal',
  showExpand: false
})

const emit = defineEmits<{
  create: [payload: CreateTaskPayload, done: (ok: boolean) => void]
  cancel: []
  expand: []
}>()

const api = useAtlasApi()
const { draft, draftRestored, clearDraft, resetAfterCreate, flushComposerDraft } = useTaskComposer()
const titleInputRef = ref<HTMLInputElement | null>(null)
const descEditorRef = ref<{ flushPendingContent?: () => string } | null>(null)
const editorResetSeq = ref(0)
const availableLabels = ref<TaskLabelItem[]>([])
const loadingLabels = ref(false)
let labelsLoadSeq = 0

const selectedLabelIds = computed<string[]>({
  get: () => draft.value.labelIds ?? [],
  set: (ids: string[]) => {
    draft.value.labelIds = ids
  }
})

const selectedLabelItems = computed(() => {
  const byId = new Map(availableLabels.value.map(l => [l.id, l]))
  return selectedLabelIds.value
    .map(id => byId.get(id))
    .filter((l): l is TaskLabelItem => Boolean(l))
})

async function loadComposerLabels(projectId: string | undefined) {
  const seq = ++labelsLoadSeq
  loadingLabels.value = true
  try {
    const list = await api.listLabels(projectId || undefined)
    if (seq !== labelsLoadSeq) return
    availableLabels.value = list
    const validIds = new Set(list.map(l => l.id))
    if (selectedLabelIds.value.some(id => !validIds.has(id))) {
      selectedLabelIds.value = selectedLabelIds.value.filter(id => validIds.has(id))
    }
  } catch {
    if (seq === labelsLoadSeq) {
      availableLabels.value = []
    }
  } finally {
    if (seq === labelsLoadSeq) {
      loadingLabels.value = false
    }
  }
}

watch(
  () => draft.value.projectId,
  (pid) => {
    void loadComposerLabels(pid || undefined)
  },
  { immediate: true }
)

const projectItems = computed(() =>
  props.projects.map(p => ({
    label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
    value: p.id
  }))
)

const cycleItems = computed(() => [
  { label: '不加入 Cycle', value: COMPOSER_NONE_VALUE },
  ...props.cycles.map(c => ({ label: c.name, value: c.id }))
])

const priorityItems = (['Urgent', 'High', 'Medium', 'Low', 'None'] as TaskPriority[]).map(p => ({
  label: PRIORITY_META[p].label,
  value: p
}))

const emojiOptions = [
  { label: '无图标', value: COMPOSER_NONE_VALUE },
  ...['⚡', '💡', '🏠', '🐛', '📌', '🔌', '🎯'].map(e => ({
    label: e,
    value: e
  }))
]

watch(
  () => props.projects,
  (list) => {
    if (!list.length) return
    if (!draft.value.projectId || !list.some(p => p.id === draft.value.projectId)) {
      draft.value.projectId = list.find(p => !p.isImplicit)?.id ?? list[0]!.id
    }
  },
  { immediate: true }
)

function focusTitle() {
  nextTick(() => {
    titleInputRef.value?.focus()
  })
}

function bumpEditorResetSeq() {
  editorResetSeq.value += 1
}

function handleClearDraft() {
  clearDraft({ projectId: draft.value.projectId })
  bumpEditorResetSeq()
}

function flushDraftBeforeHide() {
  if (titleInputRef.value && titleInputRef.value.value !== draft.value.title) {
    draft.value.title = titleInputRef.value.value
  }
  descEditorRef.value?.flushPendingContent?.()
  flushComposerDraft()
}

function handleVisibilityChange() {
  if (document.visibilityState === 'hidden') {
    flushDraftBeforeHide()
  }
}

onMounted(() => {
  focusTitle()
  window.addEventListener('pagehide', flushDraftBeforeHide)
  document.addEventListener('visibilitychange', handleVisibilityChange)
})

onBeforeUnmount(() => {
  window.removeEventListener('pagehide', flushDraftBeforeHide)
  document.removeEventListener('visibilitychange', handleVisibilityChange)
})

defineExpose({ focusTitle, bumpEditorResetSeq })

function submit() {
  const trimmed = draft.value.title.trim()
  if (!trimmed || props.submitting) return
  const continuous = draft.value.continuousAdd

  emit(
    'create',
    {
      title: trimmed,
      projectId: draft.value.projectId || undefined,
      priority: draft.value.priority,
      cycleId: draft.value.cycleId === COMPOSER_NONE_VALUE ? undefined : draft.value.cycleId,
      emoji: draft.value.emoji === COMPOSER_NONE_VALUE ? undefined : draft.value.emoji,
      descriptionMd: draft.value.descriptionMd.trim() || undefined,
      labelIds: selectedLabelIds.value.length > 0 ? selectedLabelIds.value : undefined,
      continuousAdd: continuous
    },
    (ok: boolean) => {
      if (!ok) return
      resetAfterCreate()
      bumpEditorResetSeq()
      if (continuous) {
        focusTitle()
      }
    }
  )
}

function onTitleKeydown(e: KeyboardEvent) {
  if (isComposerSubmitShortcut(e)) {
    e.preventDefault()
    submit()
  }
}
</script>

<template>
  <form class="flex h-full min-h-0 flex-col" @submit.prevent="submit">
    <!-- 主编辑区：仿 Linear 大画布 -->
    <div
      class="flex-1 min-h-0 overflow-y-auto"
      :class="variant === 'page' ? 'mx-auto w-full max-w-4xl px-4 py-6 sm:px-8 sm:py-10 space-y-5' : 'space-y-4'"
    >
      <div
        v-if="draftRestored"
        class="flex items-center justify-between gap-2 rounded-lg border border-primary/30 bg-primary/8 px-3 py-2 text-xs text-default"
      >
        <span class="truncate">已恢复未提交草稿</span>
        <button
          type="button"
          class="shrink-0 font-medium text-primary hover:underline"
          @click="handleClearDraft"
        >
          清空重写
        </button>
      </div>

      <div class="flex items-start gap-2">
        <USelect
          v-model="draft.emoji"
          :items="emojiOptions"
          size="sm"
          variant="ghost"
          class="w-24 shrink-0 mt-1"
          aria-label="图标"
        />
        <input
          ref="titleInputRef"
          v-model="draft.title"
          type="text"
          placeholder="任务标题..."
          class="min-w-0 flex-1 bg-transparent text-2xl font-semibold tracking-tight text-default placeholder:text-muted focus:outline-none py-0.5"
          :class="variant === 'page' ? 'sm:text-3xl' : 'sm:text-2xl'"
          @keydown="onTitleKeydown"
        >
      </div>

      <div v-if="selectedLabelItems.length > 0" class="flex flex-wrap items-center gap-1.5">
        <TaskLabelBadge
          v-for="label in selectedLabelItems"
          :key="label.id"
          :label="label"
          size="xs"
          removable
          @remove="selectedLabelIds = selectedLabelIds.filter(id => id !== label.id)"
        />
      </div>

      <LiveMarkdownEditor
        ref="descEditorRef"
        v-model="draft.descriptionMd"
        :project-id="draft.projectId || undefined"
        :reset-seq="editorResetSeq"
        default-mode="live"
        start-editing
        :min-rows="variant === 'page' ? 12 : 8"
        borderless
        placeholder="补充描述、验收条件或直接粘贴截图..."
        @submit-shortcut="submit"
      />
    </div>

    <!-- 底部属性栏与提交操作 -->
    <div
      class="shrink-0 border-t border-default bg-default/95"
      :class="variant === 'page' ? 'px-4 py-3 sm:px-8 pb-safe-4' : 'pt-3 mt-3'"
    >
      <div
        class="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between"
        :class="variant === 'page' ? 'mx-auto w-full max-w-4xl' : ''"
      >
        <div class="flex flex-wrap items-center gap-2">
          <USelect
            v-model="draft.projectId"
            :items="projectItems"
            size="sm"
            variant="soft"
            :ui="PROPERTY_SELECT_UI"
            class="min-w-36"
            aria-label="所属项目"
          >
            <template #leading>
              <UIcon name="i-lucide-box" class="size-3.5 text-primary" />
            </template>
            <template #item-leading>
              <span class="flex size-5 shrink-0 items-center justify-center rounded-lg bg-primary/12 text-primary">
                <UIcon name="i-lucide-box" class="size-3.5" />
              </span>
            </template>
          </USelect>
          <USelect
            v-model="draft.priority"
            :items="priorityItems"
            size="sm"
            variant="soft"
            :ui="PROPERTY_SELECT_UI"
            class="w-28"
            aria-label="优先级"
          >
            <template #leading>
              <TaskPriorityIcon :priority="draft.priority" size-class="size-3.5" />
            </template>
            <template #item-leading="{ item }">
              <TaskPriorityIcon :priority="item.value" size-class="size-4" />
            </template>
          </USelect>
          <USelect
            v-model="draft.cycleId"
            :items="cycleItems"
            size="sm"
            variant="soft"
            :ui="PROPERTY_SELECT_UI"
            class="min-w-36"
            aria-label="所属 Cycle"
          />
          <TaskLabelPicker
            v-model="selectedLabelIds"
            :labels="availableLabels"
            :loading="loadingLabels"
            compact-trigger
            placeholder="标签"
          />
        </div>

        <div class="flex flex-wrap items-center justify-between sm:justify-end gap-3">
          <USwitch
            v-model="draft.continuousAdd"
            size="sm"
            label="继续添加"
          />

          <div class="flex items-center gap-2">
            <UButton
              v-if="showExpand"
              type="button"
              color="neutral"
              variant="ghost"
              size="sm"
              icon="i-lucide-maximize-2"
              aria-label="展开到全屏编辑"
              @click="emit('expand')"
            />
            <UButton
              type="button"
              color="neutral"
              variant="ghost"
              size="sm"
              label="取消"
              @click="emit('cancel')"
            />
            <UButton
              type="submit"
              color="primary"
              size="sm"
              :loading="submitting"
              :disabled="!draft.title.trim()"
              label="创建任务"
            />
          </div>
        </div>
      </div>
    </div>
  </form>
</template>
