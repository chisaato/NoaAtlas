<script setup lang="ts">
import { PRIORITY_META, type TaskItem } from '~/types/atlas'
import {
  clampPageNumber,
  DEFAULT_LIST_PAGE_SIZE,
  LIST_PAGE_SIZE_OPTIONS,
  normalizeListPageSize,
  type ListPageSize
} from '~/api/tasks'
import { formatHiddenLabelsTitle, sliceVisibleLabels } from '~/utils/taskLabels'
import { buildWbsTreeRows, type WbsTreeRow } from '~/utils/taskWbsTree'

export type TaskListHierarchyMode = 'wbs' | 'flat'

const props = withDefaults(defineProps<{
  tasks: TaskItem[]
  loading?: boolean
  showProjectBadge?: boolean
  compact?: boolean
  hierarchyMode?: TaskListHierarchyMode
  selectable?: boolean
  selectionMode?: boolean
  selectedIds?: ReadonlySet<string>
  page?: number
  pageSize?: ListPageSize
  totalCount?: number | null
  totalPages?: number
  showPagination?: boolean
}>(), {
  hierarchyMode: undefined,
  selectable: false,
  selectionMode: false,
  selectedIds: undefined,
  page: 1,
  pageSize: DEFAULT_LIST_PAGE_SIZE,
  totalCount: null,
  totalPages: 0,
  showPagination: false
})

const emit = defineEmits<{
  select: [task: TaskItem]
  toggleComplete: [task: TaskItem]
  toggleSelect: [task: TaskItem, shiftKey: boolean]
  toggleSelectAll: [tasks: TaskItem[]]
  enterSelection: [task: TaskItem]
  'update:hierarchyMode': [mode: TaskListHierarchyMode]
  'update:page': [page: number]
  'update:pageSize': [size: ListPageSize]
}>()

const jumpPageInput = ref('')
const localHierarchyMode = ref<TaskListHierarchyMode>(props.hierarchyMode ?? 'wbs')
const collapsedIds = ref<Set<string>>(new Set())

watch(() => props.hierarchyMode, (next) => {
  if (next) {
    localHierarchyMode.value = next
  }
})

const effectiveHierarchyMode = computed<TaskListHierarchyMode>(() =>
  props.hierarchyMode ?? localHierarchyMode.value
)

const fullWbsRows = computed<WbsTreeRow[]>(() =>
  buildWbsTreeRows(props.tasks, new Set())
)

const collapsibleParentIds = computed<string[]>(() =>
  fullWbsRows.value.filter(row => row.hasLoadedChildren).map(row => row.task.id)
)

const hasCollapsibleParents = computed(() => collapsibleParentIds.value.length > 0)

const selectableTasks = computed(() =>
  props.tasks.filter(t => !t.id.startsWith('local-'))
)
const selectedInListCount = computed(() =>
  selectableTasks.value.filter(t => props.selectedIds?.has(t.id)).length
)
const hasAnySelected = computed(() => (props.selectedIds?.size ?? 0) > 0)
const isSelectionActive = computed(() => props.selectionMode || hasAnySelected.value)
const allVisibleSelected = computed(() =>
  selectableTasks.value.length > 0 && selectedInListCount.value === selectableTasks.value.length
)
const someVisibleSelected = computed(() =>
  selectedInListCount.value > 0 && !allVisibleSelected.value
)

const LONG_PRESS_MS = 400
const LONG_PRESS_MOVE_THRESHOLD_PX = 10
let longPressTimer: ReturnType<typeof setTimeout> | null = null
let suppressClickResetTimer: ReturnType<typeof setTimeout> | null = null
let longPressStartX = 0
let longPressStartY = 0
let suppressNextClick = false

function cancelLongPress() {
  if (longPressTimer !== null) {
    clearTimeout(longPressTimer)
    longPressTimer = null
  }
}

function handleRowPointerDown(row: WbsTreeRow, event: PointerEvent) {
  cancelLongPress()
  if (event.pointerType !== 'touch' || !props.selectable || isSelectionActive.value) return
  if (row.task.id.startsWith('local-')) return

  longPressStartX = event.clientX
  longPressStartY = event.clientY
  longPressTimer = setTimeout(() => {
    longPressTimer = null
    suppressNextClick = true
    if (suppressClickResetTimer !== null) clearTimeout(suppressClickResetTimer)
    suppressClickResetTimer = setTimeout(() => {
      suppressNextClick = false
      suppressClickResetTimer = null
    }, 600)
    try {
      navigator.vibrate?.(10)
    } catch {
      // 忽略不支持震动 API 的环境
    }
    emit('enterSelection', row.task)
  }, LONG_PRESS_MS)
}

function handleRowPointerMove(event: PointerEvent) {
  if (longPressTimer === null) return
  const dx = event.clientX - longPressStartX
  const dy = event.clientY - longPressStartY
  if (Math.hypot(dx, dy) > LONG_PRESS_MOVE_THRESHOLD_PX) {
    cancelLongPress()
  }
}

function handleRowContextMenu(event: MouseEvent) {
  if (suppressNextClick || longPressTimer !== null) {
    event.preventDefault()
  }
}

function handleRowClick(row: WbsTreeRow, event: MouseEvent) {
  if (suppressNextClick) {
    suppressNextClick = false
    if (suppressClickResetTimer !== null) {
      clearTimeout(suppressClickResetTimer)
      suppressClickResetTimer = null
    }
    return
  }
  if (props.selectable && isSelectionActive.value) {
    if (row.task.id.startsWith('local-')) return
    emit('toggleSelect', row.task, event.shiftKey)
    return
  }
  emit('select', row.task)
}

onUnmounted(() => {
  cancelLongPress()
  if (suppressClickResetTimer !== null) {
    clearTimeout(suppressClickResetTimer)
    suppressClickResetTimer = null
  }
})

function isRowSelected(taskId: string): boolean {
  return props.selectedIds?.has(taskId) ?? false
}

const allCollapsed = computed(() =>
  hasCollapsibleParents.value && collapsibleParentIds.value.every(id => collapsedIds.value.has(id))
)

const displayRows = computed<WbsTreeRow[]>(() => {
  if (effectiveHierarchyMode.value === 'wbs') {
    return buildWbsTreeRows(props.tasks, collapsedIds.value)
  }
  return props.tasks.map(task => ({
    task,
    depth: 0,
    hasLoadedChildren: false,
    isCollapsed: false,
    isOrphanChild: false
  }))
})

function toggleCollapse(taskId: string) {
  const next = new Set(collapsedIds.value)
  if (next.has(taskId)) {
    next.delete(taskId)
  } else {
    next.add(taskId)
  }
  collapsedIds.value = next
}

function toggleCollapseAll() {
  collapsedIds.value = allCollapsed.value
    ? new Set()
    : new Set(collapsibleParentIds.value)
}

function setHierarchyMode(mode: TaskListHierarchyMode) {
  localHierarchyMode.value = mode
  emit('update:hierarchyMode', mode)
}

function getRowIndentStyle(depth: number): Record<string, string> | undefined {
  if (depth <= 0) return undefined
  return {
    '--wbs-indent-xs': `${Math.min(depth, 2) * 12}px`,
    '--wbs-indent-sm': `${Math.min(depth, 4) * 20}px`
  }
}

const pageSizeItems = LIST_PAGE_SIZE_OPTIONS.map(size => ({
  label: `${size} 条/页`,
  value: size
}))

const effectiveTotal = computed(() => props.totalCount ?? props.tasks.length)
const effectiveTotalPages = computed(() =>
  props.totalPages > 0
    ? props.totalPages
    : (effectiveTotal.value === 0 ? 0 : Math.ceil(effectiveTotal.value / props.pageSize))
)

const rangeStart = computed(() => {
  if (effectiveTotal.value === 0 || props.tasks.length === 0) return 0
  return (props.page - 1) * props.pageSize + 1
})

const rangeEnd = computed(() => {
  if (rangeStart.value === 0) return 0
  return Math.min(effectiveTotal.value, rangeStart.value + props.tasks.length - 1)
})

const shouldRenderPagination = computed(() =>
  props.showPagination && (effectiveTotal.value > 0 || effectiveTotalPages.value > 1)
)

function handlePageUpdate(nextPage: number) {
  const clamped = clampPageNumber(nextPage, effectiveTotalPages.value || 1)
  if (clamped !== props.page) {
    emit('update:page', clamped)
  }
}

function handlePageSizeUpdate(nextSize: number) {
  emit('update:pageSize', normalizeListPageSize(nextSize))
}

function handleJumpSubmit() {
  const parsed = Number.parseInt(jumpPageInput.value.trim(), 10)
  if (Number.isNaN(parsed)) return
  const clamped = clampPageNumber(parsed, effectiveTotalPages.value || 1)
  jumpPageInput.value = ''
  if (clamped !== props.page) {
    emit('update:page', clamped)
  }
}
</script>

<template>
  <div class="rounded-lg border border-default bg-default overflow-hidden">
    <div v-if="loading && tasks.length === 0" class="divide-y divide-default">
      <div v-for="n in 5" :key="n" class="flex items-center gap-3 px-4 py-3">
        <USkeleton class="size-4 rounded-full" />
        <USkeleton class="h-4 w-18" />
        <USkeleton class="h-4 flex-1" />
        <USkeleton class="h-5 w-16" />
      </div>
    </div>

    <div v-else-if="tasks.length === 0" class="py-12 text-center text-sm text-muted">
      当前筛选下暂无任务，点击右上角「新建任务」或按 C 键创建。
    </div>

    <div v-else class="divide-y divide-default">
      <!-- 存在可折叠 WBS 父节点或已开启多选时的极简工具条 -->
      <div
        v-if="hasCollapsibleParents || (selectable && isSelectionActive)"
        class="flex flex-wrap items-center justify-between gap-2 bg-elevated/30 px-3 sm:px-4 py-1.5 text-xs text-muted"
      >
        <div class="flex items-center gap-2">
          <button
            v-if="selectable && selectableTasks.length > 0"
            type="button"
            class="inline-flex items-center gap-1.5 rounded px-1 py-0.5 text-xs hover:bg-elevated text-default transition-colors"
            :aria-label="allVisibleSelected ? '取消全选当前列表' : '全选当前列表'"
            @click="emit('toggleSelectAll', props.tasks)"
          >
            <span
              class="flex size-4 items-center justify-center rounded border transition-colors"
              :class="allVisibleSelected || someVisibleSelected
                ? 'border-primary bg-primary text-inverted'
                : 'border-accented bg-elevated/40'"
            >
              <UIcon
                v-if="allVisibleSelected"
                name="i-lucide-check"
                class="size-3"
              />
              <UIcon
                v-else-if="someVisibleSelected"
                name="i-lucide-minus"
                class="size-3"
              />
            </span>
            <span class="tabular-nums">已选 {{ selectedInListCount }}/{{ selectableTasks.length }}</span>
          </button>
          <div v-if="hasCollapsibleParents" class="flex items-center gap-1.5">
            <UIcon name="i-lucide-git-fork" class="size-3.5 shrink-0" />
            <span class="tabular-nums">{{ collapsibleParentIds.length }} 个 WBS 工作包</span>
          </div>
        </div>
        <div v-if="hasCollapsibleParents" class="flex items-center gap-1.5">
          <UButton
            v-if="effectiveHierarchyMode === 'wbs'"
            size="xs"
            color="neutral"
            variant="ghost"
            :icon="allCollapsed ? 'i-lucide-chevrons-up-down' : 'i-lucide-chevrons-down-up'"
            :label="allCollapsed ? '全部展开' : '全部折叠'"
            @click="toggleCollapseAll"
          />
          <div class="inline-flex items-center rounded-md border border-default bg-default p-0.5">
            <UButton
              size="xs"
              :color="effectiveHierarchyMode === 'wbs' ? 'primary' : 'neutral'"
              :variant="effectiveHierarchyMode === 'wbs' ? 'soft' : 'ghost'"
              label="WBS 层级"
              @click="setHierarchyMode('wbs')"
            />
            <UButton
              size="xs"
              :color="effectiveHierarchyMode === 'flat' ? 'primary' : 'neutral'"
              :variant="effectiveHierarchyMode === 'flat' ? 'soft' : 'ghost'"
              label="平铺"
              @click="setHierarchyMode('flat')"
            />
          </div>
        </div>
      </div>

      <div
        v-for="row in displayRows"
        :key="row.task.id"
        class="group flex items-start sm:items-center gap-2 sm:gap-3 px-3 sm:px-4 transition-colors cursor-pointer"
        :class="[
          compact ? 'py-2' : 'py-2.5',
          isSelectionActive ? 'select-none sm:select-auto' : '',
          isRowSelected(row.task.id)
            ? 'bg-primary/6 hover:bg-primary/10'
            : (row.depth > 0 ? 'bg-elevated/20 hover:bg-elevated/55' : 'hover:bg-elevated/50')
        ]"
        @pointerdown="handleRowPointerDown(row, $event)"
        @pointermove="handleRowPointerMove($event)"
        @pointerup="cancelLongPress()"
        @pointercancel="cancelLongPress()"
        @contextmenu="handleRowContextMenu($event)"
        @click="handleRowClick(row, $event)"
      >
        <button
          v-if="selectable"
          type="button"
          class="size-10 -ml-2 -my-1.5 sm:size-6 sm:ml-0 sm:my-0 shrink-0 items-center justify-center rounded transition-opacity focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          :class="[
            isSelectionActive ? 'flex' : 'hidden sm:flex',
            row.task.id.startsWith('local-') ? 'opacity-25 cursor-not-allowed' : (
              isRowSelected(row.task.id) || isSelectionActive
                ? 'opacity-100'
                : 'sm:opacity-0 sm:group-hover:opacity-100 sm:focus-visible:opacity-100'
            )
          ]"
          :disabled="row.task.id.startsWith('local-')"
          :aria-label="isRowSelected(row.task.id) ? `取消选择 ${row.task.displayKey}` : `选择 ${row.task.displayKey}`"
          @click.stop="emit('toggleSelect', row.task, $event.shiftKey)"
        >
          <span
            class="flex size-4 items-center justify-center rounded border transition-colors"
            :class="isRowSelected(row.task.id)
              ? 'border-primary bg-primary text-inverted'
              : 'border-accented bg-elevated/40 hover:border-primary'"
          >
            <UIcon v-if="isRowSelected(row.task.id)" name="i-lucide-check" class="size-3" />
          </span>
        </button>
        <!-- 左侧层级缩进与主体（缩进仅作用于左侧区域，保证右侧元数据列 100% 垂直对齐） -->
        <div
          class="min-w-0 flex-1 flex items-start sm:items-center gap-2 sm:gap-3"
          :class="row.depth > 0 ? 'pl-[var(--wbs-indent-xs,0px)] sm:pl-[var(--wbs-indent-sm,0px)]' : ''"
          :style="getRowIndentStyle(row.depth)"
        >
          <div
            class="min-w-0 flex-1 flex items-start sm:items-center gap-2 sm:gap-3"
            :class="row.depth > 0 ? 'border-l border-default/60 pl-2' : ''"
          >
            <!-- WBS 折叠/展开按钮或叶子占位 -->
            <template v-if="effectiveHierarchyMode === 'wbs' && hasCollapsibleParents">
              <button
                v-if="row.hasLoadedChildren"
                type="button"
                class="flex size-5 mt-1 sm:mt-0 shrink-0 items-center justify-center rounded text-muted hover:bg-elevated hover:text-default transition-colors"
                :aria-label="row.isCollapsed ? '展开子任务' : '折叠子任务'"
                @click.stop="toggleCollapse(row.task.id)"
              >
                <UIcon
                  :name="row.isCollapsed ? 'i-lucide-chevron-right' : 'i-lucide-chevron-down'"
                  class="size-3.5"
                />
              </button>
              <span v-else class="inline-block size-5 shrink-0" aria-hidden="true" />
            </template>

            <button
              type="button"
              class="size-11 -ml-2.5 -my-1.5 shrink-0 items-center justify-center rounded-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary sm:size-7 sm:-ml-1 sm:my-0"
              :class="selectable && isSelectionActive ? 'hidden sm:flex' : 'flex'"
              :aria-label="row.task.stateCategory === 'Closed' ? '重新打开任务' : '标记为已完成'"
              @click.stop="emit('toggleComplete', row.task)"
            >
              <span
                class="flex size-5 items-center justify-center rounded-full border transition-colors"
                :class="row.task.stateCategory === 'Closed'
                  ? 'border-success bg-success/15 text-success'
                  : row.task.stateCategory === 'Active'
                    ? 'border-warning bg-warning/10 text-warning hover:border-success'
                    : 'border-muted text-transparent hover:border-primary'"
              >
                <UIcon
                  :name="row.task.stateCategory === 'Closed' ? 'i-lucide-check' : row.task.stateCategory === 'Active' ? 'i-lucide-play' : 'i-lucide-check'"
                  class="size-3"
                />
              </span>
            </button>

            <div class="min-w-0 flex-1 flex flex-col gap-1 sm:flex-row sm:items-center sm:gap-3">
              <!-- 桌面端左侧定宽任务编号 -->
              <span class="hidden sm:inline-block shrink-0 font-mono text-xs text-muted w-20 truncate tabular-nums">
                {{ row.task.displayKey }}
              </span>

              <!-- 第一行（移动端）/ 标题主体（桌面端） -->
              <div class="min-w-0 flex-1 flex items-center gap-1.5 sm:gap-2">
                <span
                  v-if="(row.isOrphanChild || row.depth > 2) && (row.task.parentDisplayKey || row.task.parentKey)"
                  class="shrink-0 font-mono text-xs text-muted/80"
                  :class="{ 'sm:hidden': !row.isOrphanChild && row.depth <= 4 }"
                  :title="row.task.parentTitle || undefined"
                >
                  {{ row.task.parentDisplayKey || row.task.parentKey }} ›
                </span>
                <span v-if="row.task.emoji" class="shrink-0 text-sm leading-none">{{ row.task.emoji }}</span>
                <span
                  class="min-w-0 flex-1 text-sm text-default line-clamp-2 sm:line-clamp-none sm:truncate"
                  :class="{
                    'font-medium': row.hasLoadedChildren || row.task.childTotal > 0,
                    'line-through text-muted': row.task.stateCategory === 'Closed'
                  }"
                >
                  {{ row.task.title }}
                </span>
                <UBadge
                  v-if="row.task.id.startsWith('local-') || row.task.displayKey === '待同步'"
                  color="warning"
                  variant="subtle"
                  size="xs"
                  class="shrink-0"
                >
                  待同步
                </UBadge>
              </div>

              <!-- 移动端第二行紧凑元数据：编号 + 状态圆点与文字 + 可选项目徽章 + 阻塞标记 -->
              <div class="flex flex-wrap items-center gap-1.5 sm:hidden">
                <span class="font-mono text-xs text-muted tabular-nums">
                  {{ row.task.shortKey || row.task.displayKey }}
                </span>

                <span class="inline-flex items-center gap-1 rounded-lg px-1.5 py-0.5 text-xs/4 bg-elevated text-default">
                  <TaskStateIcon :category="row.task.stateCategory" :color="row.task.stateColor" size="xs" />
                  <span class="truncate">{{ row.task.stateName }}</span>
                </span>

                <UBadge
                  v-if="showProjectBadge"
                  color="neutral"
                  variant="soft"
                  size="xs"
                  class="max-w-28"
                >
                  {{ row.task.projectName }}
                </UBadge>

                <UBadge
                  v-if="row.task.unresolvedBlockerCount > 0"
                  color="error"
                  variant="subtle"
                  size="xs"
                  class="tabular-nums"
                >
                  阻塞 {{ row.task.unresolvedBlockerCount }}
                </UBadge>

                <TaskLabelBadge
                  v-for="label in sliceVisibleLabels(row.task.labels, 2).visible"
                  :key="label.id"
                  :label="label"
                  size="xs"
                  max-width-class="max-w-24"
                />
                <span
                  v-if="sliceVisibleLabels(row.task.labels, 2).overflowCount > 0"
                  class="shrink-0 rounded-md bg-elevated px-1.5 py-0.5 text-xs/4 text-muted tabular-nums"
                  :title="formatHiddenLabelsTitle(row.task.labels, 2)"
                >
                  +{{ sliceVisibleLabels(row.task.labels, 2).overflowCount }}
                </span>
              </div>
            </div>
          </div>
        </div>

        <!-- 桌面端右侧元数据区：统一 12px 字号、22px 高度，并通过定宽列对齐消除行间左右晃动 -->
        <div class="hidden sm:flex items-center gap-2 shrink-0">
          <div
            v-if="row.task.labels && row.task.labels.length > 0"
            class="hidden xl:flex min-w-0 shrink-0 items-center justify-end gap-1 max-w-60 overflow-hidden"
          >
            <TaskLabelBadge
              v-for="label in sliceVisibleLabels(row.task.labels, 2).visible"
              :key="label.id"
              :label="label"
              size="xs"
              max-width-class="max-w-24"
            />
            <span
              v-if="sliceVisibleLabels(row.task.labels, 2).overflowCount > 0"
              class="shrink-0 rounded-md bg-elevated px-1.5 py-0.5 text-xs/4 text-muted tabular-nums"
              :title="formatHiddenLabelsTitle(row.task.labels, 2)"
            >
              +{{ sliceVisibleLabels(row.task.labels, 2).overflowCount }}
            </span>
          </div>
          <UBadge
            v-if="row.task.unresolvedBlockerCount > 0"
            color="error"
            variant="subtle"
            size="sm"
            class="tabular-nums"
          >
            阻塞 {{ row.task.unresolvedBlockerCount }}
          </UBadge>

          <UBadge
            v-if="row.task.childTotal > 0"
            color="neutral"
            variant="outline"
            size="sm"
            class="inline-flex font-mono tabular-nums"
          >
            {{ row.task.childDone }}/{{ row.task.childTotal }}
          </UBadge>

          <UBadge
            v-if="showProjectBadge"
            color="neutral"
            variant="soft"
            size="sm"
            class="hidden md:inline-flex max-w-28"
          >
            {{ row.task.projectName }}
          </UBadge>

          <span
            class="inline-flex items-center justify-center gap-1.5 rounded-lg px-2 py-0.5 text-xs/4 bg-elevated text-default min-w-[4.75rem]"
          >
            <TaskStateIcon :category="row.task.stateCategory" :color="row.task.stateColor" size="xs" />
            <span class="truncate">{{ row.task.stateName }}</span>
          </span>

          <span class="flex w-5 items-center justify-center shrink-0" :title="`优先级：${PRIORITY_META[row.task.priority].label}`">
            <TaskPriorityIcon :priority="row.task.priority" size-class="size-4" />
          </span>

          <div class="hidden lg:flex w-24 justify-end shrink-0">
            <UBadge
              v-if="row.task.assigneeName"
              :color="row.task.assigneeKind === 'Agent' ? 'primary' : 'neutral'"
              variant="subtle"
              size="sm"
              class="max-w-full"
            >
              {{ row.task.assigneeName }}
            </UBadge>
            <span v-else class="text-xs text-muted/60 px-1">—</span>
          </div>
        </div>
      </div>

      <!-- 底部真·页码分页器 -->
      <div
        v-if="shouldRenderPagination"
        class="flex flex-col gap-2.5 sm:flex-row sm:flex-wrap sm:items-center sm:justify-between bg-elevated/25 px-3 sm:px-4 py-2.5 text-xs text-muted"
      >
        <div class="flex flex-wrap items-center gap-2">
          <span class="tabular-nums">
            第 {{ rangeStart }}–{{ rangeEnd }} 条 / 共 {{ effectiveTotal }} 条
          </span>
          <USelect
            :model-value="pageSize"
            :items="pageSizeItems"
            size="xs"
            class="w-26"
            aria-label="每页显示条数"
            @update:model-value="handlePageSizeUpdate"
          />
        </div>

        <div v-if="effectiveTotalPages > 1" class="flex flex-wrap items-center gap-2 sm:gap-3">
          <UPagination
            :page="page"
            :items-per-page="pageSize"
            :total="effectiveTotal"
            :sibling-count="1"
            show-edges
            size="xs"
            @update:page="handlePageUpdate"
          />

          <form class="flex items-center gap-1.5 shrink-0" @submit.prevent="handleJumpSubmit">
            <span class="whitespace-nowrap">跳至</span>
            <UInput
              v-model="jumpPageInput"
              type="number"
              :min="1"
              :max="effectiveTotalPages"
              size="xs"
              :placeholder="String(page)"
              aria-label="跳转页码"
              class="w-14 font-mono tabular-nums"
            />
            <span class="whitespace-nowrap">页</span>
            <UButton
              type="submit"
              size="xs"
              color="neutral"
              variant="soft"
              label="跳转"
              :disabled="!jumpPageInput.trim()"
            />
          </form>
        </div>
      </div>
    </div>
  </div>
</template>
