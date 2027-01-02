<script setup lang="ts">
import type {
  CycleItem,
  ProjectItem,
  ProjectVisibility,
  StateCategory,
  TaskItem,
  TaskLabelItem,
  TaskPriority,
  WorkflowItem,
  WorkspaceItem
} from '~/types/atlas'
import type { WorkspaceCreateTaskPayload } from '~/composables/useWorkspaceMutations'

defineProps<{
  projects: ProjectItem[]
  cycles: CycleItem[]
  workflows: WorkflowItem[]
  activeProjectId?: string
  activeCycleId?: string
  activeCycle: CycleItem | null
  initialJql: string
  createTaskSubmitting: boolean
  createViewSubmitting: boolean
  createViewError: string | null
  cycleSubmitting: boolean
  projectSubmitting: boolean
  selectedTasks: TaskItem[]
  availableLabels: TaskLabelItem[]
  bulkBusy: boolean
  bulkProgress: { done: number; total: number } | null
  isOnline: boolean
}>()

const createTaskOpen = defineModel<boolean>('createTaskOpen', { required: true })
const createViewOpen = defineModel<boolean>('createViewOpen', { required: true })
const cycleModalOpen = defineModel<boolean>('cycleModalOpen', { required: true })
const cycleTasksModalOpen = defineModel<boolean>('cycleTasksModalOpen', { required: true })
const projectModalOpen = defineModel<boolean>('projectModalOpen', { required: true })
const workspaceModalOpen = defineModel<boolean>('workspaceModalOpen', { required: true })

const emit = defineEmits<{
  createTask: [payload: WorkspaceCreateTaskPayload, done: (ok: boolean) => void]
  createView: [payload: { name: string; jql: string }]
  createCycle: [payload: { name: string; goal?: string; isActive: boolean }]
  cycleTasksChanged: []
  createProject: [payload: {
    name: string
    keyPrefix?: string | null
    description?: string | null
    parentId?: string | null
    workflowId?: string | null
    isImplicit: boolean
    visibility: ProjectVisibility
    agentInstructions?: string | null
  }]
  workspaceCreated: [created: WorkspaceItem]
  bulkMoveToProject: [projectId: string]
  bulkSetCategory: [category: StateCategory]
  bulkSetPriority: [priority: TaskPriority]
  bulkAddLabels: [labelIds: string[]]
  bulkDelete: []
  bulkClear: []
}>()
</script>

<template>
  <div>
    <LazyCreateTaskModal
      v-if="createTaskOpen"
      v-model:open="createTaskOpen"
      :projects="projects"
      :cycles="cycles"
      :default-project-id="activeProjectId"
      :default-cycle-id="activeCycleId"
      :submitting="createTaskSubmitting"
      @create="(payload, done) => emit('createTask', payload, done)"
    />
    <CreateViewModal
      v-model:open="createViewOpen"
      :initial-jql="initialJql"
      :submitting="createViewSubmitting"
      :error-message="createViewError"
      @create="(payload) => emit('createView', payload)"
    />
    <CycleModal
      v-model:open="cycleModalOpen"
      :submitting="cycleSubmitting"
      @create="(payload) => emit('createCycle', payload)"
    />
    <CycleTasksModal
      v-model:open="cycleTasksModalOpen"
      :cycle="activeCycle"
      :projects="projects"
      @changed="emit('cycleTasksChanged')"
    />
    <ProjectModal
      v-model:open="projectModalOpen"
      :projects="projects"
      :workflows="workflows"
      :submitting="projectSubmitting"
      @create="(payload) => emit('createProject', payload)"
    />
    <WorkspaceModal
      v-model:open="workspaceModalOpen"
      @created="(created) => emit('workspaceCreated', created)"
    />
    <TaskBulkActionBar
      :selected-tasks="selectedTasks"
      :projects="projects"
      :available-labels="availableLabels"
      :busy="bulkBusy"
      :progress="bulkProgress"
      :online="isOnline"
      @move-to-project="(projectId) => emit('bulkMoveToProject', projectId)"
      @set-category="(category) => emit('bulkSetCategory', category)"
      @set-priority="(priority) => emit('bulkSetPriority', priority)"
      @add-labels="(labelIds) => emit('bulkAddLabels', labelIds)"
      @delete="emit('bulkDelete')"
      @clear="emit('bulkClear')"
    />
  </div>
</template>
