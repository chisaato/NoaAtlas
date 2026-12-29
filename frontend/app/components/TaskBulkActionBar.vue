<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import {
  PRIORITY_META,
  type ProjectItem,
  type StateCategory,
  type TaskItem,
  type TaskLabelItem,
  type TaskPriority
} from '~/types/atlas'

const props = withDefaults(defineProps<{
  selectedTasks: TaskItem[]
  projects: ProjectItem[]
  availableLabels: TaskLabelItem[]
  busy?: boolean
  progress?: { done: number; total: number } | null
  online?: boolean
}>(), {
  busy: false,
  progress: null,
  online: true
})

const emit = defineEmits<{
  moveToProject: [projectId: string, projectName: string]
  setCategory: [category: StateCategory]
  setPriority: [priority: TaskPriority]
  addLabels: [labelIds: string[]]
  delete: []
  clear: []
}>()

const moveModalOpen = ref(false)
const deleteModalOpen = ref(false)
const labelPopoverOpen = ref(false)
const { searchInput: projectSearch, debouncedSearch: debouncedProjectSearch, clearSearch } = useDebouncedSearch()
const selectedTargetProjectId = ref('')
const pendingLabelIds = ref<string[]>([])

const selectedCount = computed(() => props.selectedTasks.length)
const actionsDisabled = computed(() => props.busy || !props.online || selectedCount.value === 0)

const filteredProjects = computed(() => {
  const q = debouncedProjectSearch.value.trim().toLowerCase()
  if (!q) return props.projects
  return props.projects.filter(p =>
    p.name.toLowerCase().includes(q)
    || (p.keyPrefix ?? '').toLowerCase().includes(q)
  )
})

const selectedTargetProject = computed(() =>
  props.projects.find(p => p.id === selectedTargetProjectId.value) ?? null
)

const movableCountForTarget = computed(() => {
  if (!selectedTargetProjectId.value) return 0
  return props.selectedTasks.filter(t => t.projectId !== selectedTargetProjectId.value).length
})

watch(moveModalOpen, (opened) => {
  clearSearch()
  if (opened) {
    const firstDiff = props.projects.find(p => props.selectedTasks.some(t => t.projectId !== p.id))
    selectedTargetProjectId.value = firstDiff?.id ?? props.projects[0]?.id ?? ''
  }
})

watch(labelPopoverOpen, (opened) => {
  if (opened) {
    pendingLabelIds.value = []
  }
})

function handleGlobalKeydown(e: KeyboardEvent) {
  if (e.key !== 'Escape') return
  if (selectedCount.value === 0) return
  if (moveModalOpen.value || deleteModalOpen.value || labelPopoverOpen.value || props.busy) return
  emit('clear')
}

onMounted(() => window.addEventListener('keydown', handleGlobalKeydown))
onUnmounted(() => window.removeEventListener('keydown', handleGlobalKeydown))

const stateMenuItems = computed<DropdownMenuItem[][]>(() => [[
  { label: '待办 (Open)', icon: 'i-lucide-circle-dot', onSelect: () => emit('setCategory', 'Open') },
  { label: '进行中 (Active)', icon: 'i-lucide-play-circle', onSelect: () => emit('setCategory', 'Active') },
  { label: '已结束 (Closed)', icon: 'i-lucide-check-circle-2', onSelect: () => emit('setCategory', 'Closed') }
]])

const priorityOrder: TaskPriority[] = ['Urgent', 'High', 'Medium', 'Low', 'None']

const priorityMenuItems = computed<DropdownMenuItem[][]>(() => [
  priorityOrder.map(p => ({
    label: PRIORITY_META[p].label,
    icon: PRIORITY_META[p].icon,
    onSelect: () => emit('setPriority', p)
  }))
])

function togglePendingLabel(id: string) {
  if (pendingLabelIds.value.includes(id)) {
    pendingLabelIds.value = pendingLabelIds.value.filter(x => x !== id)
  } else {
    pendingLabelIds.value = [...pendingLabelIds.value, id]
  }
}

function applyLabels() {
  if (pendingLabelIds.value.length === 0) return
  emit('addLabels', [...pendingLabelIds.value])
  labelPopoverOpen.value = false
}

function confirmMove() {
  if (!selectedTargetProject.value || movableCountForTarget.value === 0 || props.busy) return
  emit('moveToProject', selectedTargetProject.value.id, selectedTargetProject.value.name)
  moveModalOpen.value = false
}

function confirmDelete() {
  if (props.busy) return
  emit('delete')
  deleteModalOpen.value = false
}
</script>

<template>
  <Transition
    enter-active-class="transition duration-150 ease-out"
    enter-from-class="translate-y-4 opacity-0"
    enter-to-class="translate-y-0 opacity-100"
    leave-active-class="transition duration-100 ease-in"
    leave-from-class="translate-y-0 opacity-100"
    leave-to-class="translate-y-4 opacity-0"
  >
    <div
      v-if="selectedCount > 0"
      class="fixed bottom-[calc(0.75rem+env(safe-area-inset-bottom,0px))] sm:bottom-4 left-1/2 -translate-x-1/2 z-40 w-[calc(100%-1.5rem)] max-w-3xl rounded-lg border border-default bg-default/95 backdrop-blur shadow-xl px-3 py-2.5 flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2"
      role="region"
      aria-label="批量操作栏"
    >
      <div class="flex items-center justify-between gap-2 text-xs">
        <div class="flex items-center gap-2">
          <UBadge color="primary" variant="subtle" size="sm" class="tabular-nums">
            已选 {{ selectedCount }} 项
          </UBadge>
          <span v-if="busy && progress" class="text-muted tabular-nums">
            处理中 {{ progress.done }}/{{ progress.total }}
          </span>
          <span v-else-if="!online" class="text-warning">
            离线暂不可操作
          </span>
        </div>
        <UButton
          class="sm:hidden"
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-x"
          label="取消"
          :disabled="busy"
          @click="emit('clear')"
        />
      </div>

      <div class="flex flex-wrap items-center gap-1.5">
        <UButton
          class="min-h-9 px-2.5 sm:min-h-0 sm:px-2"
          size="xs"
          color="primary"
          variant="soft"
          icon="i-lucide-folder-input"
          label="移动"
          :disabled="actionsDisabled || projects.length === 0"
          @click="moveModalOpen = true"
        />

        <UDropdownMenu :items="stateMenuItems" :disabled="actionsDisabled">
          <UButton
            class="min-h-9 px-2.5 sm:min-h-0 sm:px-2"
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-circle-check"
            label="状态"
            trailing-icon="i-lucide-chevron-down"
            :disabled="actionsDisabled"
          />
        </UDropdownMenu>

        <UDropdownMenu :items="priorityMenuItems" :disabled="actionsDisabled">
          <UButton
            class="min-h-9 px-2.5 sm:min-h-0 sm:px-2"
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-signal"
            label="优先级"
            trailing-icon="i-lucide-chevron-down"
            :disabled="actionsDisabled"
          />
        </UDropdownMenu>

        <UPopover v-if="availableLabels.length > 0" v-model:open="labelPopoverOpen">
          <UButton
            class="min-h-9 px-2.5 sm:min-h-0 sm:px-2"
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-tags"
            label="标签"
            :disabled="actionsDisabled"
          />
          <template #content>
            <div class="w-60 p-2.5 space-y-2">
              <div class="text-xs font-medium text-muted">为已选任务添加标签</div>
              <div class="max-h-48 overflow-y-auto space-y-1">
                <button
                  v-for="lb in availableLabels"
                  :key="lb.id"
                  type="button"
                  class="flex w-full items-center justify-between gap-2 rounded-md px-2 py-1.5 text-xs hover:bg-elevated transition-colors"
                  @click="togglePendingLabel(lb.id)"
                >
                  <span class="flex min-w-0 items-center gap-2">
                    <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: lb.color || '#64748b' }" />
                    <span class="truncate text-default">{{ lb.name }}</span>
                  </span>
                  <UIcon
                    v-if="pendingLabelIds.includes(lb.id)"
                    name="i-lucide-check"
                    class="size-3.5 shrink-0 text-primary"
                  />
                </button>
              </div>
              <div class="flex justify-end gap-1.5 pt-1 border-t border-default">
                <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="labelPopoverOpen = false" />
                <UButton
                  size="xs"
                  color="primary"
                  label="应用"
                  :disabled="pendingLabelIds.length === 0"
                  @click="applyLabels"
                />
              </div>
            </div>
          </template>
        </UPopover>

        <UButton
          class="min-h-9 px-2.5 sm:min-h-0 sm:px-2"
          size="xs"
          color="error"
          variant="ghost"
          icon="i-lucide-trash-2"
          label="删除"
          :disabled="actionsDisabled"
          @click="deleteModalOpen = true"
        />

        <UButton
          class="hidden sm:inline-flex"
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-x"
          aria-label="取消多选"
          :disabled="busy"
          @click="emit('clear')"
        />
      </div>
    </div>
  </Transition>

  <UModal v-model:open="moveModalOpen" title="批量迁移到其他项目" :ui="{ content: 'sm:max-w-md' }">
    <template #body>
      <div class="space-y-4">
        <div class="rounded-lg border border-warning/35 bg-warning/8 px-3.5 py-2.5 text-xs text-default space-y-1">
          <div class="font-medium">
            将选中的 <span class="font-mono">{{ selectedCount }}</span> 项任务迁移到目标项目
          </div>
          <p class="text-muted">
            迁移后任务短 ID 将按目标项目重新编号，旧短 ID 会自动保留重定向；已在目标项目中的任务会自动跳过。
          </p>
        </div>

        <div class="space-y-2">
          <UInput
            v-model="projectSearch"
            size="sm"
            icon="i-lucide-search"
            placeholder="搜索目标项目名称或前缀..."
            class="w-full"
          >
            <template v-if="projectSearch" #trailing>
              <UButton
                type="button"
                size="xs"
                color="neutral"
                variant="link"
                icon="i-lucide-x"
                aria-label="清空项目搜索"
                :padded="false"
                @click="clearSearch"
              />
            </template>
          </UInput>

          <div v-if="filteredProjects.length === 0" class="rounded-lg border border-default py-6 text-center text-xs text-muted">
            无匹配目标项目
          </div>

          <div v-else class="max-h-56 overflow-y-auto divide-y divide-default rounded-lg border border-default">
            <button
              v-for="proj in filteredProjects"
              :key="proj.id"
              type="button"
              class="flex w-full min-h-10 items-center justify-between gap-2.5 px-3 py-2 text-left text-sm transition-colors hover:bg-elevated/60"
              :class="selectedTargetProjectId === proj.id ? 'bg-primary/10 text-default font-medium' : 'text-default'"
              @click="selectedTargetProjectId = proj.id"
            >
              <span class="flex min-w-0 items-center gap-2">
                <span class="flex size-5 shrink-0 items-center justify-center rounded-lg bg-primary/12 text-primary">
                  <UIcon name="i-lucide-box" class="size-3.5" />
                </span>
                <span v-if="proj.keyPrefix" class="font-mono text-xs text-muted shrink-0">{{ proj.keyPrefix }}</span>
                <span class="truncate">{{ proj.name }}</span>
              </span>
              <UIcon v-if="selectedTargetProjectId === proj.id" name="i-lucide-check" class="size-4 shrink-0 text-primary" />
            </button>
          </div>
        </div>

        <div class="flex justify-end gap-2 pt-1">
          <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="moveModalOpen = false" />
          <UButton
            type="button"
            size="sm"
            color="primary"
            :loading="busy"
            :disabled="!selectedTargetProjectId || movableCountForTarget === 0"
            :label="`确认迁移 (${movableCountForTarget})`"
            @click="confirmMove"
          />
        </div>
      </div>
    </template>
  </UModal>

  <UModal v-model:open="deleteModalOpen" title="确认批量删除" :ui="{ content: 'sm:max-w-sm' }">
    <template #body>
      <div class="space-y-4">
        <p class="text-sm text-muted">
          确定删除已选中的 <span class="font-mono text-default">{{ selectedCount }}</span> 项任务吗？此操作不可撤销。
        </p>
        <div class="flex justify-end gap-2">
          <UButton size="sm" color="neutral" variant="ghost" label="取消" @click="deleteModalOpen = false" />
          <UButton size="sm" color="error" :loading="busy" label="确认删除" @click="confirmDelete" />
        </div>
      </div>
    </template>
  </UModal>
</template>
