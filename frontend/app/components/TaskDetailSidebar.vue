<script setup lang="ts">
import type {
  CycleItem,
  TaskDetail,
  TaskLabelItem,
  TaskPriority,
  TaskResolution
} from '~/types/atlas'

const props = defineProps<{
  task: TaskDetail
  cycles: CycleItem[]
  stateItems: Array<{ label: string; value: string }>
  currentStateColor: string
  priorityItems: Array<{ label: string; value: TaskPriority; icon: string }>
  resolutionItems: Array<{ label: string; value: TaskResolution }>
  projectItems: Array<{ label: string; value: string }>
  assigneeItems: Array<{ label: string; value: string }>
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
          <span class="size-2 rounded-full shrink-0 ml-1" :style="{ backgroundColor: currentStateColor }" />
          <USelect
            v-if="stateItems.length > 0"
            :model-value="task.stateId"
            :items="stateItems"
            size="sm"
            variant="ghost"
            class="flex-1 min-w-0"
            @update:model-value="(v: string) => emit('patchState', v)"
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
            @update:model-value="(v: TaskPriority) => emit('patchPriority', v)"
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
            @update:model-value="(v: string) => emit('patchAssignee', v)"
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
            @update:model-value="(v: string) => emit('patchProject', v)"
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
            @update:model-value="(ids: string[]) => emit('patchLabels', ids)"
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
            @update:model-value="(v: TaskResolution) => emit('patchResolution', v)"
          />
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
