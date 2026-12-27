<script setup lang="ts">
import {
  CATEGORY_META,
  type ProjectLabelSetMigrationPreview,
  type ProjectWorkflowMigrationPreview
} from '~/types/atlas'
import {
  areAllStateMappingsValid,
  buildInitialLabelMappings,
  buildInitialStateMappings
} from '~/utils/workflowTransitions'

const REMOVE_LABEL_VALUE = '__REMOVE__'

const props = withDefaults(defineProps<{
  open: boolean
  mode: 'workflow' | 'labelSet'
  workflowPreview?: ProjectWorkflowMigrationPreview | null
  labelSetPreview?: ProjectLabelSetMigrationPreview | null
  submitting?: boolean
}>(), {
  workflowPreview: null,
  labelSetPreview: null,
  submitting: false
})

const emit = defineEmits<{
  'update:open': [value: boolean]
  confirmWorkflow: [stateMappings: Record<string, string>]
  confirmLabelSet: [labelMappings: Record<string, string | null>]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const stateMappings = reactive<Record<string, string>>({})
const labelMappings = reactive<Record<string, string>>({})

watch(
  () => props.workflowPreview,
  (preview) => {
    Object.keys(stateMappings).forEach(k => delete stateMappings[k])
    if (!preview) return
    Object.assign(stateMappings, buildInitialStateMappings(preview))
  },
  { immediate: true }
)

watch(
  () => props.labelSetPreview,
  (preview) => {
    Object.keys(labelMappings).forEach(k => delete labelMappings[k])
    if (!preview) return
    const initial = buildInitialLabelMappings(preview)
    for (const [oldId, targetId] of Object.entries(initial)) {
      labelMappings[oldId] = targetId ?? REMOVE_LABEL_VALUE
    }
  },
  { immediate: true }
)

const workflowTargetOptions = computed(() =>
  (props.workflowPreview?.targetStates ?? []).map(s => ({
    label: `${s.name}（${CATEGORY_META[s.category].label}）`,
    value: s.id
  }))
)

const labelTargetOptions = computed(() => [
  { label: '移除该标签', value: REMOVE_LABEL_VALUE },
  ...(props.labelSetPreview?.targetLabels ?? []).map(l => ({
    label: l.groupName ? `${l.name}（${l.groupName}）` : l.name,
    value: l.id
  }))
])

const canConfirm = computed(() => {
  if (props.submitting) return false
  if (props.mode === 'workflow') {
    return Boolean(props.workflowPreview && areAllStateMappingsValid(props.workflowPreview, stateMappings))
  }
  return Boolean(props.labelSetPreview)
})

const modalTitle = computed(() =>
  props.mode === 'workflow' ? '确认工作流状态迁移映射' : '确认标签集迁移映射'
)

const affectedProjectCount = computed(() =>
  props.mode === 'workflow'
    ? (props.workflowPreview?.affectedProjectIds.length ?? 0)
    : (props.labelSetPreview?.affectedProjectIds.length ?? 0)
)

const totalAffectedTasks = computed(() =>
  props.mode === 'workflow'
    ? (props.workflowPreview?.totalAffectedTasks ?? 0)
    : (props.labelSetPreview?.totalAffectedTasks ?? 0)
)

function handleConfirm() {
  if (!canConfirm.value) return
  if (props.mode === 'workflow') {
    emit('confirmWorkflow', { ...stateMappings })
    return
  }
  const normalized: Record<string, string | null> = {}
  for (const [oldId, targetVal] of Object.entries(labelMappings)) {
    normalized[oldId] = targetVal === REMOVE_LABEL_VALUE ? null : targetVal
  }
  emit('confirmLabelSet', normalized)
}
</script>

<template>
  <UModal v-model:open="isOpen" :title="modalTitle" :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <div class="space-y-4">
        <!-- 迁移范围摘要 -->
        <div class="rounded-lg border border-warning/35 bg-warning/8 px-3.5 py-2.5 text-xs text-default space-y-1">
          <div class="font-medium">
            <template v-if="mode === 'workflow' && workflowPreview">
              将从「{{ workflowPreview.currentWorkflowName }}」切换为「{{ workflowPreview.targetWorkflowName }}」
            </template>
            <template v-else-if="mode === 'labelSet' && labelSetPreview">
              将从「{{ labelSetPreview.currentLabelSetName || '当前标签集' }}」切换为「{{ labelSetPreview.targetLabelSetName }}」
            </template>
          </div>
          <p class="text-muted tabular-nums">
            本次变更将原子迁移 <strong class="text-default">{{ totalAffectedTasks }}</strong> 个任务<template v-if="affectedProjectCount > 1">（涵盖当前项目及 {{ affectedProjectCount - 1 }} 个继承该模板的子项目）</template>。
          </p>
        </div>

        <!-- 工作流状态逐项映射 -->
        <div
          v-if="mode === 'workflow' && workflowPreview"
          class="divide-y divide-default rounded-lg border border-default overflow-hidden"
        >
          <div
            v-for="item in workflowPreview.items"
            :key="item.oldStateId"
            class="flex flex-col sm:flex-row sm:items-center justify-between gap-2 px-3.5 py-2.5 text-xs"
          >
            <div class="flex items-center gap-2 min-w-0">
              <span class="size-2.5 shrink-0 rounded-full" :style="{ backgroundColor: item.oldColor || '#64748b' }" />
              <span class="font-medium text-default truncate">{{ item.oldStateName }}</span>
              <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums shrink-0">
                {{ item.taskCount }} 个任务
              </UBadge>
            </div>

            <div class="flex items-center gap-2 shrink-0">
              <UIcon name="i-lucide-arrow-right" class="size-3.5 text-muted hidden sm:block" />
              <USelect
                v-model="stateMappings[item.oldStateId]"
                :items="workflowTargetOptions"
                size="xs"
                class="w-full sm:w-52"
                :aria-label="`将 ${item.oldStateName} 映射到目标状态`"
              />
            </div>
          </div>
        </div>

        <!-- 标签集逐项映射 -->
        <div
          v-else-if="mode === 'labelSet' && labelSetPreview"
          class="divide-y divide-default rounded-lg border border-default overflow-hidden"
        >
          <div
            v-for="item in labelSetPreview.items"
            :key="item.oldLabelId"
            class="flex flex-col sm:flex-row sm:items-center justify-between gap-2 px-3.5 py-2.5 text-xs"
          >
            <div class="flex items-center gap-2 min-w-0">
              <span class="size-2.5 shrink-0 rounded-full" :style="{ backgroundColor: item.oldColor || '#64748b' }" />
              <span class="font-medium text-default truncate">{{ item.oldLabelName }}</span>
              <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums shrink-0">
                {{ item.taskCount }} 个任务
              </UBadge>
            </div>

            <div class="flex items-center gap-2 shrink-0">
              <UIcon name="i-lucide-arrow-right" class="size-3.5 text-muted hidden sm:block" />
              <USelect
                v-model="labelMappings[item.oldLabelId]"
                :items="labelTargetOptions"
                size="xs"
                class="w-full sm:w-52"
                :aria-label="`将 ${item.oldLabelName} 映射到目标标签`"
              />
            </div>
          </div>
        </div>

        <div class="flex justify-end gap-2 pt-1">
          <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" :disabled="submitting" @click="isOpen = false" />
          <UButton
            type="button"
            size="sm"
            color="primary"
            :loading="submitting"
            :disabled="!canConfirm"
            label="确认迁移并切换"
            @click="handleConfirm"
          />
        </div>
      </div>
    </template>
  </UModal>
</template>
