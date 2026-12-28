<script setup lang="ts">
import { createDebouncedController, SEARCH_DEBOUNCE_MS } from '~/utils/debounce'
import {
  ASSIGNEE_NONE_VALUE,
  filterAssigneeSelectItems,
  type AssigneeSelectOption
} from '~/utils/propertySelectors'

const props = withDefaults(defineProps<{
  modelValue: string
  items: AssigneeSelectOption[]
  variant?: 'sidebar' | 'pill'
  disabled?: boolean
}>(), {
  variant: 'sidebar',
  disabled: false
})

const emit = defineEmits<{
  'update:modelValue': [value: string]
}>()

const open = ref(false)
const searchInput = ref('')
const debouncedSearch = ref('')
const debouncer = createDebouncedController(SEARCH_DEBOUNCE_MS)

const selectedOption = computed(() =>
  props.items.find(i => i.value === (props.modelValue || ASSIGNEE_NONE_VALUE)) ?? props.items[0]
)

const filteredItems = computed(() =>
  filterAssigneeSelectItems(props.items, debouncedSearch.value)
)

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

watch(open, (opened) => {
  if (!opened) {
    debouncer.cancel()
    searchInput.value = ''
    debouncedSearch.value = ''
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

function selectOption(option: AssigneeSelectOption) {
  if (props.disabled) return
  open.value = false
  if (option.value !== props.modelValue) {
    emit('update:modelValue', option.value)
  }
}
</script>

<template>
  <UPopover
    v-model:open="open"
    :content="{ align: 'start', sideOffset: 6 }"
  >
    <button
      v-if="variant === 'pill'"
      type="button"
      :disabled="disabled"
      class="inline-flex items-center gap-1.5 rounded-lg bg-muted/60 dark:bg-elevated/70 pl-1.5 pr-2 py-1 text-xs text-default transition-colors hover:bg-muted dark:hover:bg-elevated disabled:opacity-50"
      aria-label="选择负责人"
    >
      <PrincipalAvatarBadge
        :name="selectedOption?.rawName"
        :principal-id="selectedOption?.principalId"
        :kind="selectedOption?.kind"
        :unassigned="selectedOption?.isUnassigned ?? true"
        size="xs"
      />
      <span class="max-w-28 truncate">{{ selectedOption?.rawName || '未指派' }}</span>
      <UIcon name="i-lucide-chevron-down" class="size-3.5 shrink-0 text-muted" />
    </button>

    <button
      v-else
      type="button"
      :disabled="disabled"
      class="flex w-full min-w-0 items-center justify-between gap-2 rounded-lg px-2 py-1.5 text-left text-sm text-default transition-colors hover:bg-elevated/70 disabled:opacity-50"
      aria-label="选择负责人"
    >
      <span class="flex min-w-0 items-center gap-2">
        <PrincipalAvatarBadge
          :name="selectedOption?.rawName"
          :principal-id="selectedOption?.principalId"
          :kind="selectedOption?.kind"
          :unassigned="selectedOption?.isUnassigned ?? true"
          size="xs"
        />
        <span class="truncate">{{ selectedOption?.rawName || '未指派' }}</span>
      </span>
      <UIcon name="i-lucide-chevron-down" class="size-4 shrink-0 text-muted" />
    </button>

    <template #content>
      <div class="min-w-56 w-64 rounded-lg border border-default bg-default p-1.5 space-y-1.5 shadow-md">
        <div class="relative flex items-center">
          <UInput
            v-model="searchInput"
            size="xs"
            icon="i-lucide-search"
            placeholder="搜索姓名、@用户名..."
            autofocus
            class="w-full"
          >
            <template v-if="searchInput" #trailing>
              <UButton
                type="button"
                size="xs"
                color="neutral"
                variant="link"
                icon="i-lucide-x"
                aria-label="清空搜索"
                :padded="false"
                @click="clearSearch"
              />
            </template>
          </UInput>
        </div>

        <div v-if="filteredItems.length === 0" class="py-4 text-center text-xs text-muted">
          无匹配成员
        </div>

        <div v-else class="max-h-64 overflow-y-auto space-y-0.5">
          <button
            v-for="item in filteredItems"
            :key="item.value"
            type="button"
            class="flex w-full min-h-10 items-center justify-between gap-2.5 rounded-lg px-2.5 py-2 text-left text-sm transition-colors hover:bg-elevated/70"
            :class="item.value === modelValue ? 'bg-primary/8 text-default font-medium' : 'text-default'"
            @click="selectOption(item)"
          >
            <span class="flex min-w-0 items-center gap-2.5">
              <PrincipalAvatarBadge
                :name="item.rawName"
                :principal-id="item.principalId"
                :kind="item.kind"
                :unassigned="item.isUnassigned"
                size="xs"
              />
              <span class="min-w-0">
                <span class="block truncate">{{ item.label }}</span>
                <span v-if="item.username" class="block truncate font-mono text-xs text-muted">
                  @{{ item.username }}
                </span>
              </span>
            </span>

            <UIcon
              v-if="item.value === modelValue"
              name="i-lucide-check"
              class="size-4 shrink-0 text-primary"
            />
          </button>
        </div>
      </div>
    </template>
  </UPopover>
</template>
