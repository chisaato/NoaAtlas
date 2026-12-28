<script setup lang="ts">
import type { ProjectItem } from '~/types/atlas'
import { createDebouncedController, SEARCH_DEBOUNCE_MS } from '~/utils/debounce'

const props = withDefaults(defineProps<{
  open: boolean
  currentProjectId: string
  currentProjectName: string
  taskKey: string
  projects: ProjectItem[]
  submitting?: boolean
}>(), {
  submitting: false
})

const emit = defineEmits<{
  'update:open': [value: boolean]
  confirm: [targetProjectId: string]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const searchInput = ref('')
const debouncedSearch = ref('')
const selectedProjectId = ref('')
const debouncer = createDebouncedController(SEARCH_DEBOUNCE_MS)

const candidateProjects = computed(() =>
  props.projects.filter(p => p.id !== props.currentProjectId)
)

const filteredProjects = computed(() => {
  const q = debouncedSearch.value.trim().toLowerCase()
  if (!q) return candidateProjects.value
  return candidateProjects.value.filter(p =>
    p.name.toLowerCase().includes(q)
    || (p.keyPrefix ?? '').toLowerCase().includes(q)
  )
})

watch(searchInput, (val) => {
  if (!val.trim()) {
    debouncer.cancel()
    debouncedSearch.value = ''
    return
  }
  debouncer.schedule(() => {
    debouncedSearch.value = val
  })
})

watch(isOpen, (opened) => {
  debouncer.cancel()
  searchInput.value = ''
  debouncedSearch.value = ''
  if (opened) {
    selectedProjectId.value = candidateProjects.value[0]?.id ?? ''
  }
})

onBeforeUnmount(() => {
  debouncer.cancel()
})

function clearSearch() {
  debouncer.cancel()
  searchInput.value = ''
  debouncedSearch.value = ''
}

function handleConfirm() {
  if (!selectedProjectId.value || props.submitting) return
  emit('confirm', selectedProjectId.value)
  isOpen.value = false
}
</script>

<template>
  <UModal
    v-model:open="isOpen"
    title="迁移到其他项目"
    :ui="{ content: 'sm:max-w-md' }"
  >
    <template #body>
      <div class="space-y-4">
        <div class="rounded-lg border border-warning/35 bg-warning/8 px-3.5 py-2.5 text-xs text-default space-y-1">
          <div class="font-medium">
            当前任务 <span class="font-mono">{{ taskKey }}</span> 位于「{{ currentProjectName }}」
          </div>
          <p class="text-muted">
            迁移后任务短 ID 将按目标项目重新编号，旧短 ID 会自动保留重定向。
          </p>
        </div>

        <div class="space-y-2">
          <UInput
            v-model="searchInput"
            size="sm"
            icon="i-lucide-search"
            placeholder="搜索目标项目名称或前缀..."
            class="w-full"
          >
            <template v-if="searchInput" #trailing>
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
            {{ candidateProjects.length === 0 ? '当前工作区暂无其他可迁移项目' : '无匹配目标项目' }}
          </div>

          <div v-else class="max-h-56 overflow-y-auto divide-y divide-default rounded-lg border border-default">
            <button
              v-for="proj in filteredProjects"
              :key="proj.id"
              type="button"
              class="flex w-full min-h-10 items-center justify-between gap-2.5 px-3 py-2 text-left text-sm transition-colors hover:bg-elevated/60"
              :class="selectedProjectId === proj.id ? 'bg-primary/10 text-default font-medium' : 'text-default'"
              @click="selectedProjectId = proj.id"
            >
              <span class="flex min-w-0 items-center gap-2">
                <span class="flex size-5 shrink-0 items-center justify-center rounded-lg bg-primary/12 text-primary">
                  <UIcon name="i-lucide-box" class="size-3.5" />
                </span>
                <span v-if="proj.keyPrefix" class="font-mono text-xs text-muted shrink-0">{{ proj.keyPrefix }}</span>
                <span class="truncate">{{ proj.name }}</span>
              </span>
              <UIcon
                v-if="selectedProjectId === proj.id"
                name="i-lucide-check"
                class="size-4 shrink-0 text-primary"
              />
            </button>
          </div>
        </div>

        <div class="flex justify-end gap-2 pt-1">
          <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="isOpen = false" />
          <UButton
            type="button"
            size="sm"
            color="primary"
            :loading="submitting"
            :disabled="!selectedProjectId"
            label="确认迁移"
            @click="handleConfirm"
          />
        </div>
      </div>
    </template>
  </UModal>
</template>
