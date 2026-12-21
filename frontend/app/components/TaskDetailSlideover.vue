<script setup lang="ts">
import {
  CATEGORY_META,
  PRIORITY_META,
  RESOLUTION_META,
  type CycleItem,
  type PrincipalItem,
  type ProjectItem,
  type TaskDetail,
  type TaskItem,
  type TaskLinkType,
  type TaskPriority,
  type TaskResolution
} from '~/types/atlas'

const props = defineProps<{
  open: boolean
  task: TaskDetail | null
  projects: ProjectItem[]
  principals: PrincipalItem[]
  cycles: CycleItem[]
  allTasks: TaskItem[]
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  // done：父级确认本次更新成功/失败后回调（可选），用于需要感知结果的字段
  patch: [idOrKey: string, payload: Record<string, unknown>, done?: (ok: boolean) => void]
  delete: [idOrKey: string]
  comment: [idOrKey: string, contentMd: string]
  addChild: [parentId: string, projectId: string, title: string]
  addLink: [sourceKey: string, targetKey: string, linkType: TaskLinkType, done: (ok: boolean) => void]
  removeLink: [sourceKey: string, targetKey: string, linkType: TaskLinkType]
  toggleCycle: [cycleId: string, taskKey: string, attached: boolean]
  navigateTask: [idOrKey: string]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const titleDraft = ref('')
const titleSaving = ref(false)
const descDraft = ref('')
const shortKeyDraft = ref('')
const commentDraft = ref('')
const childTitleDraft = ref('')
const linkTargetKey = ref('')
const linkTypeDraft = ref<TaskLinkType>('Blocks')
const linkSubmitting = ref(false)
const confirmDelete = ref(false)

watch(
  () => props.task,
  (t) => {
    titleDraft.value = t?.title ?? ''
    descDraft.value = t?.descriptionMd ?? ''
    shortKeyDraft.value = t?.shortKey ?? ''
    // 新的任务详情到达：解除标题保存中的标记，允许下一次保存
    titleSaving.value = false
    confirmDelete.value = false
  },
  { immediate: true }
)

const currentProject = computed(() =>
  props.projects.find(p => p.id === props.task?.projectId)
)

const workflowStates = computed(() =>
  currentProject.value?.effectiveWorkflow.states ?? []
)

const stateItems = computed(() =>
  workflowStates.value.map(s => ({
    label: s.name,
    value: s.id
  }))
)

const stateFallbackText = computed(() => {
  const stateName = props.task?.stateName
  return stateName
    ? `当前状态：${stateName}（所属项目未配置可选的工作流状态）`
    : '所属项目未配置工作流状态'
})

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
  props.allTasks
    .filter(t => t.id !== props.task?.id)
    .map(t => ({
      label: `${t.displayKey} · ${t.title}`,
      value: t.displayKey
    }))
)

const linkTypeItems: Array<{ label: string; value: TaskLinkType }> = [
  { label: '阻塞 (Blocks)', value: 'Blocks' },
  { label: '关联 (RelatesTo)', value: 'RelatesTo' },
  { label: '重复 (Duplicates)', value: 'Duplicates' }
]

// 标题保存统一走 blur 这一条路径：Enter 只负责让输入框失焦，避免 Enter 与 blur 重复提交；
// 保存中（父级尚未回写新详情）时再次 blur 也不重复提交，父级确认结果后解除标记
function saveTitle() {
  if (!props.task || titleSaving.value) return
  const next = titleDraft.value.trim()
  if (next && next !== props.task.title) {
    titleSaving.value = true
    emit('patch', props.task.id, { title: next }, () => {
      titleSaving.value = false
    })
  }
}

function onTitleKeydown(e: KeyboardEvent) {
  // 输入法组合中的回车（如中文选词确认）不触发保存
  if (e.isComposing || e.keyCode === 229) return
  e.preventDefault()
  const target = e.target as HTMLInputElement | null
  target?.blur()
}

function saveShortKey() {
  if (!props.task) return
  const next = shortKeyDraft.value.trim().toUpperCase()
  if (next && next !== (props.task.shortKey ?? '')) {
    emit('patch', props.task.id, { newShortKey: next })
  }
}

function saveDescription(val: string) {
  if (!props.task) return
  if (val !== (props.task.descriptionMd ?? '')) {
    emit('patch', props.task.id, { descriptionMd: val })
  }
}

function submitChild() {
  if (!props.task || !childTitleDraft.value.trim()) return
  emit('addChild', props.task.id, props.task.projectId, childTitleDraft.value.trim())
  childTitleDraft.value = ''
}

// 仅在父级确认连线成功后清空目标输入；失败（如依赖成环）时保留用户已选目标，便于调整后重试
function submitLink() {
  if (!props.task || !linkTargetKey.value || linkSubmitting.value) return
  const sourceKey = props.task.id
  const targetKey = linkTargetKey.value
  const linkType = linkTypeDraft.value
  linkSubmitting.value = true
  emit('addLink', sourceKey, targetKey, linkType, (ok: boolean) => {
    linkSubmitting.value = false
    if (ok) {
      linkTargetKey.value = ''
    }
  })
}

function submitComment() {
  if (!props.task || !commentDraft.value.trim()) return
  emit('comment', props.task.id, commentDraft.value.trim())
  commentDraft.value = ''
}
</script>

<template>
  <USlideover v-model:open="isOpen" :ui="{ content: 'sm:max-w-2xl' }">
    <template #header>
      <div v-if="task" class="flex w-full items-center justify-between gap-2">
        <div class="flex items-center gap-2 min-w-0">
          <UBadge color="neutral" variant="soft" class="font-mono">
            #{{ task.number }}
          </UBadge>
          <span v-if="task.shortKey" class="font-mono text-xs font-medium text-primary">
            {{ task.shortKey }}
          </span>
          <UBadge
            v-if="task.aliases.length > 0"
            color="neutral"
            variant="outline"
            size="xs"
            class="hidden sm:inline-flex font-mono"
          >
            别名: {{ task.aliases.join(', ') }}
          </UBadge>
        </div>

        <div class="flex items-center gap-1.5">
          <UButton
            size="xs"
            :color="task.stateCategory === 'Closed' ? 'neutral' : 'success'"
            variant="soft"
            :icon="task.stateCategory === 'Closed' ? 'i-lucide-rotate-ccw' : 'i-lucide-check'"
            :label="task.stateCategory === 'Closed' ? '重新打开' : '完成任务'"
            @click="emit('patch', task.id, { targetCategory: task.stateCategory === 'Closed' ? 'Open' : 'Closed' })"
          />

          <UButton
            v-if="!confirmDelete"
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-trash-2"
            aria-label="删除任务"
            @click="confirmDelete = true"
          />
          <UButton
            v-else
            size="xs"
            color="error"
            variant="soft"
            label="确认删除"
            @click="emit('delete', task.id)"
          />
        </div>
      </div>
    </template>

    <template #body>
      <div v-if="task" class="space-y-5">
        <div class="space-y-2">
          <input
            v-model="titleDraft"
            type="text"
            class="w-full bg-transparent text-lg font-semibold text-default focus:outline-none border-b border-transparent focus:border-primary pb-1"
            @blur="saveTitle"
            @keydown.enter="onTitleKeydown"
          >

          <div class="grid grid-cols-1 sm:grid-cols-2 gap-2.5 pt-1">
            <UFormField label="状态">
              <USelect
                v-if="workflowStates.length > 0"
                :model-value="task.stateId"
                :items="stateItems"
                size="sm"
                class="w-full"
                @update:model-value="(val: string) => emit('patch', task!.id, { stateId: val })"
              />
              <!-- 项目未配置工作流（或项目已不可用）时的友好回退：仅展示当前状态，不渲染空下拉 -->
              <p v-else class="text-sm text-muted">
                {{ stateFallbackText }}
              </p>
            </UFormField>

            <UFormField label="优先级">
              <USelect
                :model-value="task.priority"
                :items="priorityItems"
                size="sm"
                class="w-full"
                @update:model-value="(val: TaskPriority) => emit('patch', task!.id, { priority: val })"
              />
            </UFormField>

            <UFormField label="所属项目（支持跨项目迁移）">
              <USelect
                :model-value="task.projectId"
                :items="projectItems"
                size="sm"
                class="w-full"
                @update:model-value="(val: string) => val !== task!.projectId && emit('patch', task!.id, { moveToProjectId: val })"
              />
            </UFormField>

            <UFormField label="负责人">
              <USelect
                :model-value="task.assigneePrincipalId ?? '__NONE__'"
                :items="assigneeItems"
                size="sm"
                class="w-full"
                @update:model-value="(val: string) => val === '__NONE__' ? emit('patch', task!.id, { clearAssignee: true }) : emit('patch', task!.id, { assigneePrincipalId: val })"
              />
            </UFormField>

            <UFormField v-if="task.stateCategory === 'Closed'" label="完结原因 (Resolution)">
              <USelect
                :model-value="task.resolution"
                :items="resolutionItems"
                size="sm"
                class="w-full"
                @update:model-value="(val: TaskResolution) => emit('patch', task!.id, { resolution: val })"
              />
            </UFormField>

            <UFormField label="短 ID（修改后旧编号自动保留别名）">
              <div class="flex items-center gap-1.5">
                <UInput
                  v-model="shortKeyDraft"
                  size="sm"
                  placeholder="如 ENG-12（可选）"
                  class="flex-1 font-mono"
                  @keydown.enter.prevent="saveShortKey"
                />
                <UButton size="xs" color="neutral" variant="soft" label="应用" @click="saveShortKey" />
              </div>
            </UFormField>
          </div>
        </div>

        <div v-if="cycles.length > 0" class="space-y-1.5">
          <div class="text-xs font-medium text-muted">全局冲刺 (Cycles)</div>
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

        <LiveMarkdownEditor
          v-model="descDraft"
          @save="saveDescription"
          @navigate-task="emit('navigateTask', $event)"
        />

        <div class="space-y-2">
          <div class="flex items-center justify-between">
            <span class="text-xs font-semibold text-default">WBS 子任务 ({{ task.children.length }})</span>
          </div>

          <div v-if="task.children.length > 0" class="rounded-md border border-default divide-y divide-default">
            <button
              v-for="child in task.children"
              :key="child.id"
              type="button"
              class="flex w-full items-center gap-2 px-3 py-2 text-left text-xs hover:bg-elevated/50 transition-colors"
              @click="emit('navigateTask', child.id)"
            >
              <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: child.stateColor }" />
              <span class="font-mono text-muted shrink-0">{{ child.displayKey }}</span>
              <span class="flex-1 truncate text-default">{{ child.title }}</span>
              <UBadge :color="CATEGORY_META[child.stateCategory].color" variant="subtle" size="xs">
                {{ child.stateName }}
              </UBadge>
            </button>
          </div>

          <form class="flex items-center gap-2" @submit.prevent="submitChild">
            <UInput
              v-model="childTitleDraft"
              size="xs"
              placeholder="新增子任务标题，回车拆解..."
              class="flex-1"
            />
            <UButton type="submit" size="xs" color="neutral" variant="soft" label="添加子任务" :disabled="!childTitleDraft.trim()" />
          </form>
        </div>

        <div class="space-y-2">
          <div class="text-xs font-semibold text-default">DAG 依赖与关联 ({{ task.links.length }})</div>

          <div v-if="task.links.length > 0" class="rounded-md border border-default divide-y divide-default">
            <div
              v-for="(link, idx) in task.links"
              :key="idx"
              class="flex items-center gap-2 px-3 py-2 text-xs"
            >
              <UBadge
                :color="link.linkType === 'Blocks' ? 'warning' : 'neutral'"
                variant="subtle"
                size="xs"
              >
                {{ link.sourceTaskId === task.id ? (link.linkType === 'Blocks' ? '阻塞 →' : link.linkType) : (link.linkType === 'Blocks' ? '← 被阻塞于' : link.linkType) }}
              </UBadge>

              <button
                type="button"
                class="min-w-0 flex-1 truncate text-left hover:text-primary"
                @click="emit('navigateTask', link.sourceTaskId === task.id ? link.targetTaskId : link.sourceTaskId)"
              >
                <span class="font-mono text-muted mr-1.5">
                  {{ link.sourceTaskId === task.id ? link.targetKey : link.sourceKey }}
                </span>
                <span>{{ link.sourceTaskId === task.id ? link.targetTitle : link.sourceTitle }}</span>
              </button>

              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-unlink"
                aria-label="移除关系"
                @click="emit('removeLink', link.sourceTaskId, link.targetTaskId, link.linkType)"
              />
            </div>
          </div>

          <form class="flex flex-wrap items-center gap-2" @submit.prevent="submitLink">
            <USelect v-model="linkTypeDraft" :items="linkTypeItems" size="xs" class="w-36" />
            <USelectMenu
              v-model="linkTargetKey"
              :items="linkableTaskItems"
              value-key="value"
              size="xs"
              placeholder="选择目标任务"
              class="flex-1 min-w-40"
            />
            <UButton type="submit" size="xs" color="neutral" variant="soft" label="建立连线" :disabled="!linkTargetKey" :loading="linkSubmitting" />
          </form>
        </div>

        <div class="space-y-2.5 pt-1 border-t border-default">
          <div class="text-xs font-semibold text-default">动态与协作摘要</div>

          <form class="flex items-center gap-2" @submit.prevent="submitComment">
            <UInput v-model="commentDraft" size="sm" placeholder="记录进展或补充说明..." class="flex-1" />
            <UButton type="submit" size="sm" color="primary" variant="soft" label="发送" :disabled="!commentDraft.trim()" />
          </form>

          <div class="space-y-2 max-h-60 overflow-y-auto pr-1">
            <div
              v-for="act in task.activities"
              :key="act.id"
              class="rounded-md bg-elevated/50 px-3 py-2 text-xs space-y-1"
            >
              <div class="flex items-center justify-between gap-2 text-muted">
                <div class="flex items-center gap-1.5">
                  <span class="font-medium text-default">{{ act.actorName }}</span>
                  <UBadge v-if="act.actorKind === 'Agent' || act.isAgentSummary" color="primary" variant="subtle" size="xs">
                    Agent
                  </UBadge>
                  <span>{{ act.action }}</span>
                  <span v-if="act.oldValue || act.newValue" class="font-mono">
                    {{ act.oldValue ? `${act.oldValue} → ` : '' }}{{ act.newValue }}
                  </span>
                </div>
                <span class="shrink-0">{{ new Date(act.createdAt).toLocaleString('zh-CN', { month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' }) }}</span>
              </div>
              <p v-if="act.detailMd" class="text-default whitespace-pre-wrap">{{ act.detailMd }}</p>
            </div>
          </div>
        </div>
      </div>
    </template>
  </USlideover>
</template>
