<script setup lang="ts">
import type { TaskLabelItem } from '~/types/atlas'
import { createDebouncedController, SEARCH_DEBOUNCE_MS } from '~/utils/debounce'
import { groupLabelsForPicker, toggleLabelSelection } from '~/utils/taskLabels'

const props = withDefaults(defineProps<{
  modelValue: string[]
  labels: TaskLabelItem[]
  loading?: boolean
  disabled?: boolean
  placeholder?: string
  compactTrigger?: boolean
}>(), {
  loading: false,
  disabled: false,
  placeholder: '选择标签',
  compactTrigger: false
})

const emit = defineEmits<{
  'update:modelValue': [ids: string[]]
}>()

const open = ref(false)
const search = ref('')
const debouncedSearch = ref('')
const debouncer = createDebouncedController(SEARCH_DEBOUNCE_MS)

const selectedIdSet = computed(() => new Set(props.modelValue))

const selectedLabels = computed(() => {
  const byId = new Map(props.labels.map(l => [l.id, l]))
  return props.modelValue
    .map(id => byId.get(id))
    .filter((l): l is TaskLabelItem => Boolean(l))
})

const groupedLabels = computed(() => groupLabelsForPicker(props.labels, debouncedSearch.value))

function handleToggle(label: TaskLabelItem) {
  if (props.disabled) return
  const next = toggleLabelSelection(props.modelValue, label, props.labels)
  emit('update:modelValue', next)
}

function handleRemove(labelId: string) {
  if (props.disabled) return
  emit('update:modelValue', props.modelValue.filter(id => id !== labelId))
}

function clearSearch() {
  debouncer.cancel()
  search.value = ''
  debouncedSearch.value = ''
}

watch(search, (val) => {
  if (!val.trim()) {
    debouncer.cancel()
    debouncedSearch.value = ''
    return
  }
  debouncer.schedule(() => {
    debouncedSearch.value = val
  })
})

watch(open, (opened) => {
  if (!opened) {
    clearSearch()
  }
})

onBeforeUnmount(() => {
  debouncer.cancel()
})
</script>

<template>
  <div class="flex flex-wrap items-center gap-1.5 min-w-0">
    <template v-if="!compactTrigger">
      <TaskLabelBadge
        v-for="item in selectedLabels"
        :key="item.id"
        :label="item"
        size="xs"
        :removable="!disabled"
        @remove="handleRemove(item.id)"
      />
    </template>

    <UPopover
      v-model:open="open"
      :content="{ align: 'start', sideOffset: 6 }"
    >
      <UButton
        type="button"
        size="xs"
        color="neutral"
        :variant="compactTrigger ? 'soft' : 'ghost'"
        icon="i-lucide-tags"
        :loading="loading"
        :disabled="disabled"
        class="rounded-lg"
      >
        <template v-if="compactTrigger && selectedLabels.length > 0">
          标签 ({{ selectedLabels.length }})
        </template>
        <template v-else>
          {{ selectedLabels.length > 0 ? '编辑' : placeholder }}
        </template>
      </UButton>

      <template #content>
        <div class="w-68 rounded-lg border border-default bg-default p-2 space-y-2 shadow-md">
          <UInput
            v-model="search"
            size="xs"
            icon="i-lucide-search"
            placeholder="搜索标签或分组..."
            autofocus
            class="w-full"
          >
            <template v-if="search" #trailing>
              <UButton
                type="button"
                size="xs"
                color="neutral"
                variant="link"
                icon="i-lucide-x"
                aria-label="清空标签搜索"
                :padded="false"
                @click="clearSearch"
              />
            </template>
          </UInput>

          <div v-if="loading && labels.length === 0" class="space-y-1.5 p-1">
            <USkeleton class="h-6 w-full rounded-lg" />
            <USkeleton class="h-6 w-5/6 rounded-lg" />
          </div>

          <div v-else-if="groupedLabels.length === 0" class="py-5 text-center text-xs text-muted">
            {{ labels.length === 0 ? '暂无可用标签' : '无匹配标签' }}
          </div>

          <div v-else class="max-h-64 overflow-y-auto space-y-2 pr-0.5">
            <div
              v-for="group in groupedLabels"
              :key="group.key"
              class="space-y-0.5"
            >
              <div class="flex items-center justify-between px-1.5 py-0.5 text-xs text-muted">
                <span class="font-medium truncate">{{ group.title }}</span>
                <span v-if="group.exclusive" class="shrink-0 text-xs text-muted/80">互斥单选</span>
              </div>

              <button
                v-for="item in group.labels"
                :key="item.id"
                type="button"
                class="flex w-full items-center justify-between gap-2 rounded-lg px-2 py-1.5 text-left text-xs transition-colors hover:bg-elevated/70"
                :class="selectedIdSet.has(item.id) ? 'bg-primary/8 text-default' : 'text-default'"
                @click="handleToggle(item)"
              >
                <span class="flex min-w-0 items-center gap-2">
                  <span
                    class="size-2.5 shrink-0 rounded-full"
                    :style="{ backgroundColor: item.color || '#64748b' }"
                  />
                  <span class="truncate">{{ item.name }}</span>
                </span>

                <span class="flex shrink-0 items-center gap-1.5">
                  <span
                    v-if="item.scope === 'project' || item.projectId"
                    class="rounded bg-elevated px-1 py-0.5 text-xs text-muted"
                  >
                    项目
                  </span>
                  <UIcon
                    v-if="selectedIdSet.has(item.id)"
                    name="i-lucide-check"
                    class="size-3.5 text-primary"
                  />
                  <span
                    v-else
                    class="size-3.5 rounded border border-default/80"
                    :class="group.exclusive ? 'rounded-full' : 'rounded'"
                  />
                </span>
              </button>
            </div>
          </div>
        </div>
      </template>
    </UPopover>
  </div>
</template>
