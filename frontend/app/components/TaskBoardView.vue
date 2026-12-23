<script setup lang="ts">
import {
  CATEGORY_META,
  PRIORITY_META,
  type ProjectItem,
  type StateCategory,
  type TaskItem,
  type TaskPriority
} from '~/types/atlas'

export type ColumnAxis = 'category' | 'state' | 'priority'
export type SwimlaneAxis = 'none' | 'category' | 'project' | 'assignee' | 'priority'

const props = defineProps<{
  tasks: TaskItem[]
  projects: ProjectItem[]
  activeProject?: ProjectItem
  columnAxis: ColumnAxis
  swimlaneAxis: SwimlaneAxis
}>()

const emit = defineEmits<{
  select: [task: TaskItem]
  moveTask: [task: TaskItem, target: { category?: StateCategory; stateId?: string; priority?: TaskPriority }]
  toggleComplete: [task: TaskItem]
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

interface SwimlaneDef {
  key: string
  label: string
  tasks: TaskItem[]
}

const swimlanes = computed<SwimlaneDef[]>(() => {
  if (props.swimlaneAxis === 'none') {
    return [{ key: 'all', label: '全部', tasks: props.tasks }]
  }

  const groups = new Map<string, { label: string; tasks: TaskItem[] }>()
  for (const t of props.tasks) {
    let key = 'unassigned'
    let label = '未分组'
    if (props.swimlaneAxis === 'category') {
      key = t.stateCategory
      label = CATEGORY_META[t.stateCategory].label
    } else if (props.swimlaneAxis === 'project') {
      key = t.projectId
      label = t.projectPrefix ? `${t.projectPrefix} · ${t.projectName}` : t.projectName
    } else if (props.swimlaneAxis === 'assignee') {
      key = t.assigneePrincipalId ?? 'unassigned'
      label = t.assigneeName ?? '未认领'
    } else if (props.swimlaneAxis === 'priority') {
      key = t.priority
      label = PRIORITY_META[t.priority].label
    }

    if (!groups.has(key)) {
      groups.set(key, { label, tasks: [] })
    }
    groups.get(key)!.tasks.push(t)
  }

  return Array.from(groups.entries()).map(([key, v]) => ({
    key,
    label: v.label,
    tasks: v.tasks
  }))
})

function cellTasks(laneTasks: TaskItem[], col: ColumnDef): TaskItem[] {
  if (props.columnAxis === 'state' && col.stateId) {
    return laneTasks.filter(t => t.stateId === col.stateId)
  }
  if (props.columnAxis === 'priority' && col.priority) {
    return laneTasks.filter(t => t.priority === col.priority)
  }
  return laneTasks.filter(t => t.stateCategory === col.category)
}

const draggingTask = ref<TaskItem | null>(null)
const dragOverKey = ref<string | null>(null)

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
    emit('moveTask', task, { stateId: col.stateId })
  } else if (props.columnAxis === 'priority' && col.priority && task.priority !== col.priority) {
    emit('moveTask', task, { priority: col.priority })
  } else if (props.columnAxis === 'category' && col.category && task.stateCategory !== col.category) {
    emit('moveTask', task, { category: col.category })
  }
}
</script>

<template>
  <div class="space-y-4 overflow-x-auto pb-2">
    <div
      v-for="lane in swimlanes"
      :key="lane.key"
      class="min-w-[680px] rounded-lg border border-default bg-elevated/30 overflow-hidden"
    >
      <div
        v-if="swimlaneAxis !== 'none'"
        class="flex items-center justify-between border-b border-default bg-elevated/70 px-3.5 py-2"
      >
        <div class="flex items-center gap-2 text-xs font-semibold text-default">
          <span>{{ lane.label }}</span>
          <UBadge color="neutral" variant="soft" size="xs">{{ lane.tasks.length }}</UBadge>
        </div>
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
              <span
                v-if="col.color"
                class="size-2 rounded-full"
                :style="{ backgroundColor: col.color }"
              />
              <span>{{ col.label }}</span>
            </div>
            <span class="font-mono text-xs text-muted">{{ cellTasks(lane.tasks, col).length }}</span>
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
              <div class="flex items-center justify-between gap-2">
                <div class="flex items-center gap-1.5 min-w-0">
                  <span class="font-mono text-xs text-muted tabular-nums">{{ task.displayKey }}</span>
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
                <span class="inline-flex items-center gap-1 rounded bg-elevated px-2 py-0.5 text-xs/4 text-muted">
                  <span class="size-1.5 rounded-full" :style="{ backgroundColor: task.stateColor }" />
                  {{ task.stateName }}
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
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
