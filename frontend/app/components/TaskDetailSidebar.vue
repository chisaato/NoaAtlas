<script setup lang="ts">
import type {
  CycleItem,
  StateCategory,
  TaskDetail,
  TaskLabelItem,
  TaskPriority,
  TaskResolution
} from '~/types/atlas'
import {
  buildStatePillStyle,
  PROPERTY_SELECT_UI,
  type AssigneeSelectOption
} from '~/utils/propertySelectors'
import { getProjectWorkflowSettingsPath } from '~/utils/settingsNav'

export interface StateSelectOption {
  label: string
  value: string
  category: StateCategory
  color: string
}

const props = defineProps<{
  task: TaskDetail
  cycles: CycleItem[]
  stateItems: StateSelectOption[]
  currentStateColor: string
  priorityItems: Array<{ label: string; value: TaskPriority }>
  resolutionItems: Array<{ label: string; value: TaskResolution }>
  projectItems: Array<{ label: string; value: string }>
  assigneeItems: AssigneeSelectOption[]
  pickerLabels: TaskLabelItem[]
  selectedLabelIds: string[]
  shortKeyDraft: string
  shortKeyDirty: boolean
  onlineRestricted: boolean
}>()

const emit = defineEmits<{
  'update:shortKeyDraft': [value: string]
  patchState: [stateId: string]
  patchPriority: [priority: TaskPriority]
  patchAssignee: [val: string]
  patchProject: [projectId: string]
  patchResolution: [resolution: TaskResolution]
  patchLabels: [labelIds: string[]]
  saveShortKey: []
  copyTaskId: []
  toggleCycle: [cycleId: string, taskId: string, attached: boolean]
}>()

const selectedAssigneeOption = computed(() =>
  props.assigneeItems.find(a => a.value === (props.task.assigneePrincipalId ?? '__NONE__')) ?? props.assigneeItems[0]
)

const workflowSettingsPath = computed(() =>
  props.task.projectId ? getProjectWorkflowSettingsPath(props.task.projectId) : null
)
</script>

<template>
  <aside class="w-full lg:w-64 shrink-0 lg:sticky lg:top-8 space-y-4 border-t border-default/70 pt-6 lg:border-t-0 lg:pt-1">
    <div class="text-xs font-medium text-muted px-1">
      属性
    </div>

    <div class="space-y-1.5">
      <!-- 状态（唯一显式主完成/状态流转入口） -->
      <div class="flex items-center gap-2">
        <span class="w-14 shrink-0 text-xs text-muted px-1">状态</span>
        <div class="flex-1 min-w-0 flex items-center gap-1.5">
          <TaskStateIcon
            :category="task.stateCategory"
            :color="currentStateColor"
            size="sm"
            class="ml-0.5"
          />
          <USelect
            v-if="stateItems.length > 0"
            :model-value="task.stateId"
            :items="stateItems"
            size="sm"
            variant="ghost"
            :ui="PROPERTY_SELECT_UI"
            class="flex-1 min-w-0"
            @update:model-value="(v: string) => emit('patchState', v)"
          >
            <template #item-label="{ item }">
              <span
                class="inline-flex items-center gap-1.5 rounded-lg border px-2 py-0.5 text-xs font-medium text-default"
                :style="buildStatePillStyle(item.color, item.category)"
              >
                <TaskStateIcon :category="item.category" :color="item.color" size="xs" />
                <span>{{ item.label }}</span>
              </span>
            </template>

            <template v-if="workflowSettingsPath" #content-bottom>
              <div class="mt-1 border-t border-default/70 pt-1">
                <NuxtLink
                  :to="workflowSettingsPath"
                  class="flex items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-xs text-muted transition-colors hover:bg-elevated/70 hover:text-default"
                >
                  <span class="inline-flex items-center gap-1.5">
                    <UIcon name="i-lucide-git-branch" class="size-3.5 text-primary" />
                    <span>查看工作流</span>
                  </span>
                  <UIcon name="i-lucide-arrow-up-right" class="size-3.5" />
                </NuxtLink>
              </div>
            </template>
          </USelect>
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
            :ui="PROPERTY_SELECT_UI"
            class="flex-1 min-w-0"
            @update:model-value="(v: TaskPriority) => emit('patchPriority', v)"
          >
            <template #item-leading="{ item }">
              <TaskPriorityIcon :priority="item.value" size-class="size-4" />
            </template>
          </USelect>
        </div>
      </div>

      <!-- 负责人 -->
      <div class="flex items-center gap-2">
        <span class="w-14 shrink-0 text-xs text-muted px-1">负责人</span>
        <div class="flex-1 min-w-0 flex items-center gap-1.5">
          <PrincipalAvatarBadge
            :name="selectedAssigneeOption?.rawName"
            :principal-id="selectedAssigneeOption?.principalId"
            :kind="selectedAssigneeOption?.kind"
            :unassigned="selectedAssigneeOption?.isUnassigned ?? true"
            size="xs"
          />
          <USelect
            :model-value="task.assigneePrincipalId ?? '__NONE__'"
            :items="assigneeItems"
            size="sm"
            variant="ghost"
            :ui="PROPERTY_SELECT_UI"
            class="flex-1 min-w-0"
            @update:model-value="(v: string) => emit('patchAssignee', v)"
          >
            <template #item-leading="{ item }">
              <PrincipalAvatarBadge
                :name="item.rawName"
                :principal-id="item.principalId"
                :kind="item.kind"
                :unassigned="item.isUnassigned"
                size="xs"
              />
            </template>
          </USelect>
        </div>
      </div>

      <!-- 所属项目 -->
      <div class="flex items-center gap-2">
        <span class="w-14 shrink-0 text-xs text-muted px-1">项目</span>
        <div class="flex-1 min-w-0 flex items-center gap-1.5">
          <span class="flex size-5 shrink-0 items-center justify-center rounded-lg bg-primary/12 text-primary">
            <UIcon name="i-lucide-box" class="size-3.5" />
          </span>
          <USelect
            :model-value="task.projectId"
            :items="projectItems"
            size="sm"
            variant="ghost"
            :ui="PROPERTY_SELECT_UI"
            class="flex-1 min-w-0"
            @update:model-value="(v: string) => emit('patchProject', v)"
          >
            <template #item-leading>
              <span class="flex size-5 shrink-0 items-center justify-center rounded-lg bg-primary/12 text-primary">
                <UIcon name="i-lucide-box" class="size-3.5" />
              </span>
            </template>
          </USelect>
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
            @update:model-value="(ids: string[]) => emit('patchLabels', ids)"
          />
        </div>
      </div>

      <!-- 完结原因（仅已结束时显示） -->
      <div v-if="task.stateCategory === 'Closed'" class="flex items-center gap-2">
        <span class="w-14 shrink-0 text-xs text-muted px-1">完结</span>
        <div class="flex-1 min-w-0 flex items-center gap-1.5">
          <TaskResolutionIcon :resolution="task.resolution" size-class="size-4" class="ml-0.5" />
          <USelect
            :model-value="task.resolution"
            :items="resolutionItems"
            size="sm"
            variant="ghost"
            :ui="PROPERTY_SELECT_UI"
            class="flex-1 min-w-0"
            @update:model-value="(v: TaskResolution) => emit('patchResolution', v)"
          >
            <template #item-leading="{ item }">
              <TaskResolutionIcon :resolution="item.value" size-class="size-4" />
            </template>
          </USelect>
        </div>
      </div>

      <!-- 短 ID + 快捷复制 -->
      <div class="flex items-center gap-2 pt-1">
        <span class="w-14 shrink-0 text-xs text-muted px-1">短 ID</span>
        <div class="flex-1 min-w-0 flex items-center gap-1">
          <UInput
            :model-value="shortKeyDraft"
            size="sm"
            variant="ghost"
            placeholder="如 ENG-12"
            class="flex-1 min-w-0 font-mono"
            :ui="{ base: 'text-base sm:text-sm' }"
            @update:model-value="(v: string) => emit('update:shortKeyDraft', v)"
            @keydown.enter.prevent="emit('saveShortKey')"
          />
          <UButton
            v-if="shortKeyDirty"
            size="xs"
            color="primary"
            variant="soft"
            label="保存"
            @click="emit('saveShortKey')"
          />
          <UButton
            v-else
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-copy"
            aria-label="复制任务 ID"
            @click="emit('copyTaskId')"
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
</template>
