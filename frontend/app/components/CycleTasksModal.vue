<script setup lang="ts">
import type { CycleItem, ProjectItem, TaskItem } from '~/types/atlas'

const props = defineProps<{
  open: boolean
  cycle: CycleItem | null
  projects: ProjectItem[]
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  changed: []
}>()

const api = useAtlasApi()
const toast = useToast()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const selectedProjectId = ref('')
const keyword = ref('')
const loading = ref(false)
const busyTaskId = ref<string | null>(null)
const candidates = ref<TaskItem[]>([])

const projectItems = computed(() =>
  props.projects.map(p => ({
    label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
    value: p.id
  }))
)

async function loadCandidates() {
  if (!selectedProjectId.value) {
    candidates.value = []
    return
  }
  loading.value = true
  try {
    candidates.value = await api.listTasks({
      projectId: selectedProjectId.value,
      includeSubtree: true,
      q: keyword.value.trim() || undefined,
      limit: 100
    })
  } catch (err) {
    toast.add({
      title: '读取项目任务失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    loading.value = false
  }
}

watch(isOpen, (opened) => {
  if (!opened) return
  keyword.value = ''
  if (!selectedProjectId.value || !props.projects.some(p => p.id === selectedProjectId.value)) {
    selectedProjectId.value = props.projects[0]?.id ?? ''
  }
  void loadCandidates()
})

watch(selectedProjectId, () => {
  if (isOpen.value) {
    void loadCandidates()
  }
})

let timer: ReturnType<typeof setTimeout> | null = null
watch(keyword, () => {
  if (!isOpen.value) return
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => {
    void loadCandidates()
  }, 200)
})

onUnmounted(() => {
  if (timer) clearTimeout(timer)
})

function isInCycle(task: TaskItem): boolean {
  return Boolean(props.cycle && task.cycleIds.includes(props.cycle.id))
}

async function toggleTask(task: TaskItem) {
  if (!props.cycle || busyTaskId.value) return
  const attached = isInCycle(task)
  busyTaskId.value = task.id
  try {
    if (attached) {
      await api.removeTaskFromCycle(props.cycle.id, task.id)
      task.cycleIds = task.cycleIds.filter(id => id !== props.cycle!.id)
    } else {
      await api.addTaskToCycle(props.cycle.id, task.id)
      task.cycleIds = [...task.cycleIds, props.cycle.id]
    }
    emit('changed')
  } catch (err) {
    toast.add({
      title: '更新 Cycle 任务失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    busyTaskId.value = null
  }
}
</script>

<template>
  <UModal
    v-model:open="isOpen"
    :title="cycle ? `拉入任务到「${cycle.name}」` : '管理 Cycle 任务'"
    :ui="{ content: 'sm:max-w-xl' }"
  >
    <template #body>
      <div class="space-y-3">
        <div class="flex flex-col sm:flex-row gap-2">
          <USelect
            v-model="selectedProjectId"
            :items="projectItems"
            placeholder="选择来源项目"
            size="sm"
            class="sm:w-52 shrink-0"
          />
          <UInput
            v-model="keyword"
            icon="i-lucide-search"
            size="sm"
            placeholder="搜索编号或标题"
            class="flex-1"
          />
        </div>

        <div class="max-h-80 overflow-y-auto rounded-md border border-default divide-y divide-default">
          <div v-if="loading" class="p-4 space-y-2">
            <USkeleton v-for="n in 4" :key="n" class="h-8 w-full" />
          </div>

          <div v-else-if="candidates.length === 0" class="py-10 text-center text-xs text-muted">
            该项目下暂无匹配任务
          </div>

          <div
            v-for="task in candidates"
            v-else
            :key="task.id"
            class="flex items-center justify-between gap-2 px-3 py-2 text-xs hover:bg-elevated/40"
          >
            <div class="flex items-center gap-2 min-w-0">
              <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: task.stateColor }" />
              <span class="font-mono text-muted shrink-0">{{ task.displayKey }}</span>
              <span class="truncate text-default">{{ task.title }}</span>
            </div>

            <UButton
              size="xs"
              :color="isInCycle(task) ? 'primary' : 'neutral'"
              :variant="isInCycle(task) ? 'soft' : 'outline'"
              :icon="isInCycle(task) ? 'i-lucide-check' : 'i-lucide-plus'"
              :label="isInCycle(task) ? '已加入' : '加入'"
              :loading="busyTaskId === task.id"
              class="shrink-0"
              @click="toggleTask(task)"
            />
          </div>
        </div>

        <div class="flex justify-end">
          <UButton color="neutral" variant="soft" label="完成" @click="isOpen = false" />
        </div>
      </div>
    </template>
  </UModal>
</template>
