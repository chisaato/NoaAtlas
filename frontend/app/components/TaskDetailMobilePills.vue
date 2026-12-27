<script setup lang="ts">
import type { TaskDetail, TaskPriority } from '~/types/atlas'
import type { StateSelectOption } from '~/components/TaskDetailSidebar.vue'
import {
  buildStatePillStyle,
  PROPERTY_SELECT_UI,
  type AssigneeSelectOption
} from '~/utils/propertySelectors'
import { getProjectWorkflowSettingsPath } from '~/utils/settingsNav'

const props = defineProps<{
  task: TaskDetail
  stateItems: StateSelectOption[]
  currentStateColor: string
  priorityItems: Array<{ label: string; value: TaskPriority }>
  assigneeItems: AssigneeSelectOption[]
  projectItems: Array<{ label: string; value: string }>
}>()

const emit = defineEmits<{
  patchState: [stateId: string]
  patchPriority: [priority: TaskPriority]
  patchAssignee: [val: string]
  patchProject: [projectId: string]
}>()

const selectedAssigneeOption = computed(() =>
  props.assigneeItems.find(a => a.value === (props.task.assigneePrincipalId ?? '__NONE__')) ?? props.assigneeItems[0]
)

const workflowSettingsPath = computed(() =>
  props.task.projectId ? getProjectWorkflowSettingsPath(props.task.projectId) : null
)
</script>

<template>
  <div class="flex flex-wrap items-center gap-1.5 lg:hidden">
    <div
      class="inline-flex items-center gap-1 rounded-lg border pl-2 pr-1 py-0.5"
      :style="buildStatePillStyle(currentStateColor, task.stateCategory)"
    >
      <TaskStateIcon :category="task.stateCategory" :color="currentStateColor" size="xs" />
      <USelect
        v-if="stateItems.length > 0"
        :model-value="task.stateId"
        :items="stateItems"
        size="xs"
        variant="none"
        :ui="PROPERTY_SELECT_UI"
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
              class="flex items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-xs text-muted hover:bg-elevated/70 hover:text-default"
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
      <span v-else class="text-xs text-muted px-1">{{ task.stateName || '未配置' }}</span>
    </div>

    <div class="inline-flex items-center gap-1 rounded-lg bg-muted/60 dark:bg-elevated/70 pl-2 pr-1 py-0.5">
      <TaskPriorityIcon :priority="task.priority" />
      <USelect
        :model-value="task.priority"
        :items="priorityItems"
        size="xs"
        variant="none"
        :ui="PROPERTY_SELECT_UI"
        @update:model-value="(v: TaskPriority) => emit('patchPriority', v)"
      >
        <template #item-leading="{ item }">
          <TaskPriorityIcon :priority="item.value" size-class="size-4" />
        </template>
      </USelect>
    </div>

    <div class="inline-flex items-center gap-1 rounded-lg bg-muted/60 dark:bg-elevated/70 pl-1.5 pr-1 py-0.5">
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
        size="xs"
        variant="none"
        :ui="PROPERTY_SELECT_UI"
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

    <div class="inline-flex items-center gap-1 rounded-lg bg-muted/60 dark:bg-elevated/70 pl-2 pr-1 py-0.5">
      <UIcon name="i-lucide-box" class="size-3.5 shrink-0 text-primary" />
      <USelect
        :model-value="task.projectId"
        :items="projectItems"
        size="xs"
        variant="none"
        :ui="PROPERTY_SELECT_UI"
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
</template>
