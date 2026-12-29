<script setup lang="ts">
import {
  CATEGORY_META,
  PRIORITY_META,
  type ProjectItem,
  type StateCategory,
  type TaskItem,
  type TaskPriority
} from '~/types/atlas'
import { groupTasksByAxis, type TaskGroupAxis, type TaskGroupBucket } from '~/utils/taskGrouping'
import { formatHiddenLabelsTitle, sliceVisibleLabels } from '~/utils/taskLabels'
import {
  canTransitionState,
  formatStrictTransitionHint,
  getAllowedTargetStates,
  resolveFullWorkflowForProject
} from '~/utils/workflowTransitions'

export type ColumnAxis = 'category' | 'state' | 'priority'
export type SwimlaneAxis = TaskGroupAxis

export interface BoardColumnPaginationState {
  hasMore: boolean
  loadingMore: boolean
  totalCount?: number | null
  error?: string | null
}

const props = defineProps<{
  tasks: TaskItem[]
  projects: ProjectItem[]
  activeProject?: ProjectItem
  columnAxis: ColumnAxis
  swimlaneAxis: SwimlaneAxis
  columnPagination?: Partial<Record<StateCategory, BoardColumnPaginationState>>
}>()

const emit = defineEmits<{
  select: [task: TaskItem]
  moveTask: [task: TaskItem, target: { category?: StateCategory; stateId?: string; priority?: TaskPriority }]
  toggleComplete: [task: TaskItem]
  loadMoreColumn: [category: StateCategory]
}>()

interface ColumnDef {
  key: string
  label: string
  color?: string
  category?: StateCategory
  stateId?: string
  priority?: TaskPriority
}

const columns = computed<ColumnDef[]>(() => {
  if (props.columnAxis === 'state' && props.activeProject) {
    return props.activeProject.effectiveWorkflow.states.map(s => ({
      key: s.id,
      label: s.name,
      color: s.color,
      stateId: s.id,
      category: s.category
    }))
  }

  if (props.columnAxis === 'priority') {
    const order: TaskPriority[] = ['Urgent', 'High', 'Medium', 'Low', 'None']
    return order.map(p => ({
      key: p,
      label: PRIORITY_META[p].label,
      priority: p
    }))
  }

  const cats: StateCategory[] = ['Open', 'Active', 'Closed']
  return cats.map(c => ({
    key: c,
    label: CATEGORY_META[c].label,
    category: c
  }))
})

const swimlanes = computed<TaskGroupBucket[]>(() =>
  groupTasksByAxis(props.tasks, props.swimlaneAxis, '全部')
)

function cellTasks(laneTasks: TaskItem[], col: ColumnDef): TaskItem[] {
  if (props.columnAxis === 'state' && col.stateId) {
    return laneTasks.filter(t => t.stateId === col.stateId)
  }
  if (props.columnAxis === 'priority' && col.priority) {
    return laneTasks.filter(t => t.priority === col.priority)
  }
  return laneTasks.filter(t => t.stateCategory === col.category)
}

function getColumnPagination(col: ColumnDef): BoardColumnPaginationState | null {
  if (!col.category || !props.columnPagination) return null
  if (props.columnAxis === 'state') {
    // 工作流状态轴下同一阶段可能有多个状态列，仅在该阶段的最后一个状态列底展示分页按钮
    const sameCategoryCols = columns.value.filter(c => c.category === col.category)
    if (sameCategoryCols[sameCategoryCols.length - 1]?.key !== col.key) {
      return null
    }
  }
  return props.columnPagination[col.category] ?? null
}

function formatColumnCount(laneTasks: TaskItem[], col: ColumnDef): string {
  const count = cellTasks(laneTasks, col).length
  if (props.swimlaneAxis !== 'none' || props.columnAxis !== 'category') {
    return String(count)
  }
  const page = getColumnPagination(col)
  if (page?.totalCount != null && page.totalCount > count) {
    return `${count}/${page.totalCount}`
  }
  return String(count)
}

const draggingTask = ref<TaskItem | null>(null)
const dragOverKey = ref<string | null>(null)
const toast = useToast()
const ws = useAtlasWorkspace()

function resolveTaskFullWorkflow(task: TaskItem) {
  const proj = props.projects.find(p => p.id === task.projectId) ?? props.activeProject
  const wfId = proj?.effectiveWorkflowId ?? proj?.effectiveWorkflow.id
  return resolveFullWorkflowForProject(wfId, ws.meta.value.workflows)
}

function onDragStart(task: TaskItem) {
  draggingTask.value = task
}

// 拖拽被取消（Esc、拖出窗口等）时 dragend 仍会触发，而 drop 不会：在此兜底清理残留状态
function onDragEnd() {
  draggingTask.value = null
  dragOverKey.value = null
}

function onDrop(col: ColumnDef) {
  const task = draggingTask.value
  draggingTask.value = null
  dragOverKey.value = null
  if (!task) return

  if (props.columnAxis === 'state' && col.stateId && task.stateId !== col.stateId) {
    const fullWorkflow = resolveTaskFullWorkflow(task)
    if (fullWorkflow?.strictTransitions && !canTransitionState(fullWorkflow, task.stateId, col.stateId)) {
      toast.add({
        title: '严格流转模式已拦截',
        description: formatStrictTransitionHint(fullWorkflow, task.stateId, col.label),
        color: 'warning'
      })
      return
    }
    emit('moveTask', task, { stateId: col.stateId })
  } else if (props.columnAxis === 'priority' && col.priority && task.priority !== col.priority) {
    emit('moveTask', task, { priority: col.priority })
  } else if (props.columnAxis === 'category' && col.category && task.stateCategory !== col.category) {
    const fullWorkflow = resolveTaskFullWorkflow(task)
    if (fullWorkflow?.strictTransitions) {
      const allowedNext = getAllowedTargetStates(fullWorkflow, task.stateId)
        .filter(s => s.id !== task.stateId && s.category === col.category)
      if (allowedNext.length === 0) {
        toast.add({
          title: '严格流转模式已拦截',
          description: formatStrictTransitionHint(fullWorkflow, task.stateId, col.label),
          color: 'warning'
        })
        return
      }
      emit('moveTask', task, { stateId: allowedNext[0]!.id })
      return
    }
    emit('moveTask', task, { category: col.category })
  }
}
</script>

<template>
  <div data-atlas-board-scroll class="space-y-4 overflow-x-auto pb-2">
    <div
      v-for="(lane, laneIdx) in swimlanes"
      :key="lane.key"
      class="min-w-[680px] rounded-lg border border-default bg-elevated/30 overflow-hidden"
    >
      <div
        v-if="swimlaneAxis !== 'none'"
        class="flex items-center justify-between gap-2 border-b border-default bg-elevated/70 px-3.5 py-2"
        :class="swimlaneAxis === 'wbs' && lane.headerTask ? 'cursor-pointer hover:bg-elevated transition-colors' : ''"
        @click="swimlaneAxis === 'wbs' && lane.headerTask ? emit('select', lane.headerTask) : undefined"
      >
        <div class="flex items-center gap-2 min-w-0 text-xs font-semibold text-default">
          <TaskStateIcon
            v-if="swimlaneAxis === 'wbs' && lane.headerTask"
            :category="lane.headerTask.stateCategory"
            :color="lane.headerTask.stateColor"
            size="xs"
            class="shrink-0"
          />
          <span
            v-if="swimlaneAxis === 'wbs' && lane.headerKey"
            class="font-mono text-xs font-normal text-muted shrink-0 tabular-nums"
          >
            {{ lane.headerKey }}
          </span>
          <span class="truncate">{{ lane.label }}</span>
          <UBadge
            v-if="swimlaneAxis === 'wbs' && lane.progress"
            color="neutral"
            variant="outline"
            size="xs"
            class="font-mono tabular-nums shrink-0"
          >
            {{ lane.progress.done }}/{{ lane.progress.total }}
          </UBadge>
          <UBadge v-else color="neutral" variant="soft" size="xs" class="shrink-0">
            {{ lane.tasks.length }}
          </UBadge>
        </div>
        <UIcon
          v-if="swimlaneAxis === 'wbs' && lane.headerTask"
          name="i-lucide-arrow-up-right"
          class="size-3.5 shrink-0 text-muted"
          aria-hidden="true"
        />
      </div>

      <div
        class="grid divide-x divide-default"
        :style="{ gridTemplateColumns: `repeat(${columns.length}, minmax(220px, 1fr))` }"
      >
        <div
          v-for="col in columns"
          :key="col.key"
          class="flex flex-col min-h-40 transition-colors"
          :class="dragOverKey === `${lane.key}:${col.key}` ? 'bg-primary/5' : ''"
          @dragover.prevent="dragOverKey = `${lane.key}:${col.key}`"
          @dragleave="dragOverKey = null"
          @drop.prevent="onDrop(col)"
        >
          <div class="flex items-center justify-between border-b border-default/70 px-3 py-2 bg-default/60">
            <div class="flex items-center gap-1.5 text-xs font-medium text-default">
              <TaskStateIcon
                v-if="col.category"
                :category="col.category"
                :color="col.color"
                size="xs"
              />
              <span>{{ col.label }}</span>
            </div>
            <span class="font-mono text-xs text-muted tabular-nums">{{ formatColumnCount(lane.tasks, col) }}</span>
          </div>

          <div class="flex-1 space-y-2 p-2.5">
            <div
              v-for="task in cellTasks(lane.tasks, col)"
              :key="task.id"
              draggable="true"
              class="rounded-md border border-default bg-default p-2.5 shadow-2xs hover:border-primary/50 transition-colors cursor-pointer space-y-1.5"
              @dragstart="onDragStart(task)"
              @dragend="onDragEnd"
              @click="emit('select', task)"
            >
              <div
                v-if="swimlaneAxis !== 'wbs' && (task.parentDisplayKey || task.parentKey)"
                class="truncate text-xs text-muted/80"
                :title="task.parentTitle ? `${task.parentDisplayKey || task.parentKey} · ${task.parentTitle}` : (task.parentDisplayKey || task.parentKey) ?? undefined"
              >
                ↗ {{ task.parentDisplayKey || task.parentKey }}<template v-if="task.parentTitle"> · {{ task.parentTitle }}</template>
              </div>

              <div class="flex items-center justify-between gap-2">
                <div class="flex items-center gap-1.5 min-w-0">
                  <span class="font-mono text-xs text-muted tabular-nums">{{ task.displayKey }}</span>
                  <UBadge
                    v-if="task.id.startsWith('local-') || task.displayKey === '待同步'"
                    color="warning"
                    variant="subtle"
                    size="xs"
                    class="shrink-0"
                  >
                    待同步
                  </UBadge>
                  <span v-if="task.emoji" class="text-xs leading-none">{{ task.emoji }}</span>
                </div>
                <button
                  type="button"
                  class="flex size-4 shrink-0 items-center justify-center rounded-full border transition-colors"
                  :class="task.stateCategory === 'Closed' ? 'border-success bg-success/15 text-success' : 'border-muted/60 text-transparent hover:border-primary'"
                  @click.stop="emit('toggleComplete', task)"
                >
                  <UIcon name="i-lucide-check" class="size-2.5" />
                </button>
              </div>

              <div
                class="text-[13px] font-medium text-default leading-snug line-clamp-2"
                :class="{ 'line-through text-muted': task.stateCategory === 'Closed' }"
              >
                {{ task.title }}
              </div>

              <div class="flex flex-wrap items-center gap-1.5 pt-1">
                <span class="inline-flex items-center gap-1 rounded-lg bg-elevated px-2 py-0.5 text-xs/4 text-muted">
                  <TaskStateIcon :category="task.stateCategory" :color="task.stateColor" size="xs" />
                  {{ task.stateName }}
                </span>

                <TaskLabelBadge
                  v-for="label in sliceVisibleLabels(task.labels, 2).visible"
                  :key="label.id"
                  :label="label"
                  size="xs"
                  max-width-class="max-w-24"
                />
                <span
                  v-if="sliceVisibleLabels(task.labels, 2).overflowCount > 0"
                  class="shrink-0 rounded-md bg-elevated px-1.5 py-0.5 text-xs/4 text-muted tabular-nums"
                  :title="formatHiddenLabelsTitle(task.labels, 2)"
                >
                  +{{ sliceVisibleLabels(task.labels, 2).overflowCount }}
                </span>

                <UBadge
                  v-if="task.unresolvedBlockerCount > 0"
                  color="error"
                  variant="subtle"
                  size="sm"
                >
                  阻塞 {{ task.unresolvedBlockerCount }}
                </UBadge>

                <UBadge
                  v-if="task.childTotal > 0"
                  color="neutral"
                  variant="outline"
                  size="sm"
                  class="font-mono"
                >
                  {{ task.childDone }}/{{ task.childTotal }}
                </UBadge>

                <span
                  v-if="task.assigneeName"
                  class="ml-auto text-xs truncate max-w-24"
                  :class="task.assigneeKind === 'Agent' ? 'text-primary font-medium' : 'text-muted'"
                >
                  {{ task.assigneeName }}
                </span>
              </div>
            </div>

            <!-- 按列分页加载更多（防止 Closed 历史归档撑爆看板） -->
            <div
              v-if="laneIdx === swimlanes.length - 1 && col.category && getColumnPagination(col)?.hasMore"
              class="pt-1 space-y-1"
            >
              <p
                v-if="getColumnPagination(col)?.error"
                class="text-xs text-error text-center px-1"
              >
                {{ getColumnPagination(col)?.error }}
              </p>
              <UButton
                size="xs"
                color="neutral"
                variant="soft"
                block
                :loading="getColumnPagination(col)?.loadingMore"
                :icon="getColumnPagination(col)?.error ? 'i-lucide-rotate-cw' : 'i-lucide-chevrons-down'"
                :label="col.category === 'Closed' ? '加载更多已结束任务' : '加载更多'"
                @click="emit('loadMoreColumn', col.category)"
              />
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
