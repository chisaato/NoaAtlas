<script setup lang="ts">
import type { BoardColumnPaginationState, ColumnAxis, SwimlaneAxis } from '~/components/TaskBoardView.vue'
import { STARMAP_SAFE_NODE_LIMIT } from '~/composables/useWorkspaceTaskFeed'

type ListPageSize = 20 | 50 | 100
import type {
  ProjectItem,
  StarMapGraph,
  StateCategory,
  TaskItem,
  TaskPriority
} from '~/types/atlas'
import { TASK_GROUP_BY_ITEMS } from '~/utils/taskGrouping'
import { DEFAULT_TASK_SORT, type TaskSortField } from '~/utils/taskSorting'

defineProps<{
  sortedTasks: TaskItem[]
  groupedList: Array<{ key: string; label: string; tasks: TaskItem[] }>
  loading: boolean
  listPage: number
  listPageSize: ListPageSize
  listTotalCount: number | null
  listTotalPages: number | null
  boardColumnPagination: Partial<Record<StateCategory, BoardColumnPaginationState>>
  scopedStarMap: StarMapGraph
  starMapExceedsLimit: boolean
  isDefaultSort: boolean
  listDisplayModified: boolean
  boardDisplayModified: boolean
  isCrossProjectWorkflowFallback: boolean
  effectiveColumnAxis: ColumnAxis
  selectionMode: boolean
  selectedIds: Set<string>
  selectedTasksCount: number
}>()

const includeClosed = defineModel<boolean>('includeClosed', { required: true })
const forceRenderLargeGraph = defineModel<boolean>('forceRenderLargeGraph', { required: true })

const ws = useAtlasWorkspace()

const emit = defineEmits<{
  selectTask: [taskOrKey: TaskItem | string]
  toggleComplete: [task: TaskItem]
  toggleSelect: [task: TaskItem, shiftKey?: boolean]
  toggleSelectAll: []
  enterSelection: []
  exitSelection: []
  updatePage: [page: number]
  updatePageSize: [pageSize: ListPageSize]
  moveTask: [task: TaskItem, target: { stateId?: string; category?: StateCategory; priority?: TaskPriority }]
  loadMoreColumn: [category: StateCategory]
  openJql: []
  resetListDisplay: []
  resetBoardDisplay: []
  sortFieldChange: [value: TaskSortField]
}>()

const groupByItems = TASK_GROUP_BY_ITEMS

const columnAxisItems: Array<{ label: string; value: ColumnAxis }> = [
  { label: '阶段三态 (Open/Active/Closed)', value: 'category' },
  { label: '工作流状态', value: 'state' },
  { label: '优先级', value: 'priority' }
]
</script>

<template>
  <div>
    <!-- 移动端 (< md) 素净列表 + 就近排序控制 -->
    <div class="md:hidden space-y-2.5">
      <div class="flex flex-wrap items-center justify-between gap-2 px-0.5">
        <TaskSortControl
          :model-value="ws.sortField.value"
          :dir="ws.sortDir.value"
          aria-label="任务排序字段"
          @update:model-value="(val) => emit('sortFieldChange', val)"
          @toggle-dir="ws.toggleTaskSortDir()"
        />
        <div class="flex items-center gap-1.5">
          <UButton
            v-if="!isDefaultSort"
            size="xs" color="neutral" variant="ghost" label="重置"
            @click="ws.setTaskSort(DEFAULT_TASK_SORT.field, DEFAULT_TASK_SORT.dir)"
          />
          <UButton
            v-if="sortedTasks.length > 0"
            size="xs"
            :color="selectionMode || selectedTasksCount > 0 ? 'primary' : 'neutral'"
            :variant="selectionMode || selectedTasksCount > 0 ? 'soft' : 'outline'"
            :icon="selectionMode || selectedTasksCount > 0 ? 'i-lucide-check' : 'i-lucide-list-checks'"
            :label="selectionMode || selectedTasksCount > 0 ? '完成' : '多选'"
            @click="selectionMode || selectedTasksCount > 0 ? emit('exitSelection') : emit('enterSelection')"
          />
        </div>
      </div>

      <TaskListView
        :tasks="sortedTasks"
        :loading="loading"
        :show-project-badge="ws.scopeKind.value === 'cycle'"
        :compact="ws.compactDensity.value"
        :selectable="true"
        :selection-mode="selectionMode"
        :selected-ids="selectedIds"
        :page="listPage"
        :page-size="listPageSize"
        :total-count="listTotalCount ?? undefined"
        :total-pages="listTotalPages ?? undefined"
        :show-pagination="true"
        @select="(item) => emit('selectTask', item)"
        @toggle-complete="(item) => emit('toggleComplete', item)"
        @toggle-select="(task, shiftKey) => emit('toggleSelect', task, shiftKey)"
        @toggle-select-all="emit('toggleSelectAll')"
        @enter-selection="emit('enterSelection')"
        @update:page="(p) => emit('updatePage', p)"
        @update:page-size="(s) => emit('updatePageSize', s)"
      />
    </div>

    <!-- 桌面端 (md+) -->
    <div class="hidden md:block">
      <!-- 列表模式：就近提供排序、分组与紧凑密度 -->
      <template v-if="ws.displayMode.value === 'list'">
        <div class="space-y-3">
          <div class="flex flex-wrap items-center justify-between gap-2 px-0.5">
            <div class="flex flex-wrap items-center gap-2">
              <TaskSortControl
                :model-value="ws.sortField.value"
                :dir="ws.sortDir.value"
                aria-label="列表排序字段"
                @update:model-value="(val) => emit('sortFieldChange', val)"
                @toggle-dir="ws.toggleTaskSortDir()"
              />

              <div class="h-4 w-px bg-default" />

              <div class="flex items-center gap-1.5">
                <span class="text-xs text-muted">分组</span>
                <USelect
                  v-model="ws.groupBy.value"
                  :items="groupByItems"
                  size="xs"
                  class="w-32"
                  aria-label="列表分组维度"
                />
              </div>

              <UButton
                size="xs"
                :color="ws.compactDensity.value ? 'primary' : 'neutral'"
                :variant="ws.compactDensity.value ? 'soft' : 'outline'"
                icon="i-lucide-rows-3"
                label="紧凑"
                @click="ws.compactDensity.value = !ws.compactDensity.value"
              />
            </div>

            <UButton
              v-if="listDisplayModified"
              size="xs"
              color="neutral"
              variant="ghost"
              label="重置显示"
              @click="emit('resetListDisplay')"
            />
          </div>

          <div class="space-y-4">
            <div v-for="(group, groupIdx) in groupedList" :key="group.key" class="space-y-1.5">
              <div v-if="group.label" class="flex items-center gap-2 px-1 text-xs font-medium text-muted">
                <span>{{ group.label }}</span>
                <span class="font-mono text-xs">{{ group.tasks.length }}</span>
              </div>
              <TaskListView
                :tasks="group.tasks"
                :loading="loading"
                :show-project-badge="ws.scopeKind.value === 'cycle'"
                :compact="ws.compactDensity.value"
                :hierarchy-mode="ws.groupBy.value === 'none' ? undefined : 'flat'"
                :selectable="true"
                :selection-mode="selectionMode"
                :selected-ids="selectedIds"
                :page="listPage"
                :page-size="listPageSize"
                :total-count="listTotalCount ?? undefined"
                :total-pages="listTotalPages ?? undefined"
                :show-pagination="groupIdx === groupedList.length - 1"
                @select="(item) => emit('selectTask', item)"
                @toggle-complete="(item) => emit('toggleComplete', item)"
                @toggle-select="(task, shiftKey) => emit('toggleSelect', task, shiftKey)"
                @toggle-select-all="emit('toggleSelectAll')"
                @update:page="(p) => emit('updatePage', p)"
                @update:page-size="(s) => emit('updatePageSize', s)"
              />
            </div>
          </div>
        </div>
      </template>

      <!-- 看板模式：泳道、列轴与列内排序就近下沉至此 -->
      <div v-else-if="ws.displayMode.value === 'board'" class="space-y-3">
        <div class="flex flex-wrap items-center justify-between gap-2 px-0.5">
          <div class="flex flex-wrap items-center gap-2">
            <div class="flex items-center gap-1.5">
              <span class="text-xs text-muted">泳道</span>
              <USelect
                v-model="ws.groupBy.value"
                :items="groupByItems"
                size="xs"
                class="w-32"
                aria-label="看板泳道"
              />
            </div>

            <div class="flex items-center gap-1.5">
              <span class="text-xs text-muted">列轴</span>
              <USelect
                v-model="ws.columnAxis.value"
                :items="columnAxisItems"
                size="xs"
                class="w-52"
                aria-label="看板列轴"
              />
            </div>

            <div class="h-4 w-px bg-default" />

            <TaskSortControl
              :model-value="ws.sortField.value"
              :dir="ws.sortDir.value"
              aria-label="看板列内排序字段"
              @update:model-value="(val) => emit('sortFieldChange', val)"
              @toggle-dir="ws.toggleTaskSortDir()"
            />

            <span v-if="isCrossProjectWorkflowFallback" class="text-xs text-warning">
              跨项目 Cycle 已按阶段三态对齐
            </span>
          </div>

          <UButton
            v-if="boardDisplayModified"
            size="xs"
            color="neutral"
            variant="ghost"
            label="重置显示"
            @click="emit('resetBoardDisplay')"
          />
        </div>

        <TaskBoardView
          :tasks="sortedTasks"
          :projects="ws.meta.value.projects as ProjectItem[]"
          :active-project="ws.activeProject.value"
          :column-axis="effectiveColumnAxis"
          :swimlane-axis="(ws.groupBy.value as SwimlaneAxis)"
          :column-pagination="boardColumnPagination"
          @select="(item) => emit('selectTask', item)"
          @move-task="(task, target) => emit('moveTask', task, target)"
          @toggle-complete="(item) => emit('toggleComplete', item)"
          @load-more-column="(cat) => emit('loadMoreColumn', cat)"
        />
      </div>

      <!-- 星图模式 -->
      <template v-else>
        <div
          v-if="starMapExceedsLimit"
          class="rounded-lg border border-default bg-elevated/30 p-8 text-center space-y-3"
        >
          <UIcon name="i-lucide-sparkles" class="size-7 mx-auto text-warning" />
          <div class="text-sm font-medium text-default">
            当前范围包含 {{ scopedStarMap.nodes.length }} 个任务节点
          </div>
          <p class="text-xs text-muted max-w-md mx-auto">
            为保持依赖关系清晰和画布流畅，建议先在上方套用 View、Ready 或 JQL 收窄范围（推荐 ≤ {{ STARMAP_SAFE_NODE_LIMIT }} 节点）。
          </p>
          <div class="flex items-center justify-center gap-2 pt-1">
            <UButton
              size="xs"
              color="primary"
              variant="soft"
              icon="i-lucide-filter"
              label="打开 JQL 收窄范围"
              @click="emit('openJql')"
            />
            <UButton
              size="xs"
              color="neutral"
              variant="outline"
              :label="`仍然渲染全部 ${scopedStarMap.nodes.length} 个节点`"
              @click="forceRenderLargeGraph = true"
            />
          </div>
        </div>

        <StarMapCanvas
          v-else
          v-model:include-closed="includeClosed"
          :graph="scopedStarMap"
          :loading="loading"
          @select-node="(item) => emit('selectTask', item)"
          @open-filter="emit('openJql')"
        />
      </template>
    </div>
  </div>
</template>
