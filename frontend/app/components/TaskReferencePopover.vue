<script setup lang="ts">
import type { TaskSuggestItem } from '~/types/atlas'

const props = defineProps<{
  open: boolean
  query: string
  projectId?: string
  rect: { top: number; left: number; bottom: number; right: number } | null
}>()

const emit = defineEmits<{
  select: [item: TaskSuggestItem]
  close: []
}>()

const api = useAtlasApi()
const cache = useAtlasCache()

const items = ref<TaskSuggestItem[]>([])
const loading = ref(false)
const activeIndex = ref(0)
let reqSeq = 0
let debounceTimer: ReturnType<typeof setTimeout> | null = null

const popoverStyle = computed(() => {
  if (!props.rect || typeof window === 'undefined') return {}
  const width = Math.min(360, Math.max(240, window.innerWidth - 16))
  const left = Math.min(Math.max(8, props.rect.left), window.innerWidth - width - 8)
  const spaceBelow = window.innerHeight - props.rect.bottom - 12
  if (spaceBelow < 220 && props.rect.top > 220) {
    return {
      left: `${left}px`,
      bottom: `${window.innerHeight - props.rect.top + 6}px`,
      width: `${width}px`
    }
  }
  return {
    left: `${left}px`,
    top: `${props.rect.bottom + 6}px`,
    width: `${width}px`
  }
})

function filterLocalCache(rawQuery: string): TaskSuggestItem[] {
  const entities = cache.listCachedTaskEntitiesSync()
  if (entities.length === 0) return []
  const q = rawQuery.trim().replace(/^#/, '').toLowerCase()
  const matched = entities.filter((t) => {
    if (!q) return true
    const haystack = `${t.displayKey} ${t.number} ${t.shortKey ?? ''} ${t.title}`.toLowerCase()
    return haystack.includes(q)
  })
  matched.sort((a, b) => {
    const aSame = props.projectId && a.projectId === props.projectId ? 1 : 0
    const bSame = props.projectId && b.projectId === props.projectId ? 1 : 0
    if (aSame !== bSame) return bSame - aSame
    return (b.updatedAt ?? '').localeCompare(a.updatedAt ?? '')
  })
  return matched.slice(0, 8).map(t => ({
    id: t.id,
    number: t.number,
    shortKey: t.shortKey ?? null,
    displayKey: t.displayKey,
    title: t.title,
    projectId: t.projectId,
    projectPrefix: t.projectPrefix ?? null,
    projectName: t.projectName,
    stateCategory: t.stateCategory,
    stateName: t.stateName,
    stateColor: t.stateColor
  }))
}

async function fetchSuggestions(rawQuery: string) {
  const seq = ++reqSeq
  loading.value = true
  try {
    const remote = await api.suggestTasks({
      q: rawQuery,
      projectId: props.projectId,
      limit: 8
    })
    if (seq !== reqSeq) return
    items.value = remote
    activeIndex.value = 0
  } catch {
    if (seq !== reqSeq) return
    // 网络异常时保留本地缓存候选
  } finally {
    if (seq === reqSeq) loading.value = false
  }
}

watch(
  () => [props.open, props.query, props.projectId] as const,
  ([open, q]) => {
    if (debounceTimer) {
      clearTimeout(debounceTimer)
      debounceTimer = null
    }
    if (!open) {
      reqSeq += 1
      items.value = []
      loading.value = false
      activeIndex.value = 0
      return
    }
    const localHits = filterLocalCache(q)
    if (localHits.length > 0) {
      items.value = localHits
      activeIndex.value = 0
    }
    debounceTimer = setTimeout(() => {
      void fetchSuggestions(q)
    }, 180)
  },
  { immediate: true }
)

onBeforeUnmount(() => {
  if (debounceTimer) clearTimeout(debounceTimer)
})

function handleKeyDown(event: KeyboardEvent): boolean {
  if (!props.open) return false
  if (event.key === 'Escape') {
    event.preventDefault()
    emit('close')
    return true
  }
  if (event.key === 'ArrowDown') {
    event.preventDefault()
    if (items.value.length > 0) {
      activeIndex.value = (activeIndex.value + 1) % items.value.length
    }
    return true
  }
  if (event.key === 'ArrowUp') {
    event.preventDefault()
    if (items.value.length > 0) {
      activeIndex.value = (activeIndex.value - 1 + items.value.length) % items.value.length
    }
    return true
  }
  if (event.key === 'Enter' || event.key === 'Tab') {
    const selected = items.value[activeIndex.value]
    if (!selected) return false
    event.preventDefault()
    emit('select', selected)
    return true
  }
  return false
}

defineExpose({ handleKeyDown })
</script>

<template>
  <Teleport to="body">
    <div
      v-if="open && rect"
      :style="popoverStyle"
      class="fixed z-50 overflow-hidden rounded-lg border border-default bg-default shadow-lg"
      role="listbox"
      aria-label="引用任务联想"
      @mousedown.prevent
    >
      <div v-if="loading && items.length === 0" class="px-3 py-2.5 text-xs text-muted">
        正在搜索任务…
      </div>
      <div v-else-if="items.length === 0" class="px-3 py-2.5 text-xs text-muted">
        未找到匹配任务
      </div>
      <ul v-else class="max-h-64 overflow-y-auto py-1">
        <li v-for="(item, idx) in items" :key="item.id">
          <button
            type="button"
            class="flex w-full items-center gap-2 px-2.5 py-1.5 text-left text-xs transition-colors"
            :class="idx === activeIndex ? 'bg-primary/12 text-default' : 'text-default hover:bg-elevated/80'"
            role="option"
            :aria-selected="idx === activeIndex"
            @mouseenter="activeIndex = idx"
            @click="emit('select', item)"
          >
            <span
              class="size-2 shrink-0 rounded-full"
              :style="{ backgroundColor: item.stateColor || '#64748b' }"
              aria-hidden="true"
            />
            <span class="shrink-0 font-mono font-medium text-primary">{{ item.displayKey }}</span>
            <span class="min-w-0 flex-1 truncate">{{ item.title }}</span>
            <span v-if="item.projectPrefix || item.projectName" class="shrink-0 rounded bg-elevated px-1.5 py-0.5 text-xs text-muted">
              {{ item.projectPrefix || item.projectName }}
            </span>
          </button>
        </li>
      </ul>
    </div>
  </Teleport>
</template>
