<script setup lang="ts">
import type { PermissionDefinitionItem, PermissionEffect } from '~/types/atlas'

const props = withDefaults(defineProps<{
  definitions: PermissionDefinitionItem[]
  modelValue: Record<string, PermissionEffect>
  readonly?: boolean
}>(), {
  readonly: false
})

const emit = defineEmits<{
  'update:modelValue': [value: Record<string, PermissionEffect>]
}>()

const searchQuery = ref('')
const activeCategory = ref<string>('__ALL__')
const onlyConfigured = ref(false)
const onlyHighRisk = ref(false)
const collapsedCategories = ref<Set<string>>(new Set())
const seenCategories = new Set<string>()

watch(
  () => props.definitions,
  (defs) => {
    const next = new Set(collapsedCategories.value)
    let changed = false
    for (const def of defs) {
      if (!seenCategories.has(def.category)) {
        seenCategories.add(def.category)
        next.add(def.category)
        changed = true
      }
    }
    if (changed) {
      collapsedCategories.value = next
    }
  },
  { immediate: true }
)

const isAutoExpanded = computed(() =>
  Boolean(searchQuery.value.trim()) || activeCategory.value !== '__ALL__'
)

function isGroupCollapsed(categoryKey: string): boolean {
  if (isAutoExpanded.value) return false
  return collapsedCategories.value.has(categoryKey)
}

const categories = computed(() => {
  const map = new Map<string, { key: string; label: string; count: number }>()
  for (const def of props.definitions) {
    const existing = map.get(def.category)
    if (existing) {
      existing.count += 1
    } else {
      map.set(def.category, { key: def.category, label: def.categoryLabel, count: 1 })
    }
  }
  return Array.from(map.values())
})

const filteredDefinitions = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return props.definitions.filter((def) => {
    if (activeCategory.value !== '__ALL__' && def.category !== activeCategory.value) return false
    if (onlyConfigured.value && !props.modelValue[def.key]) return false
    if (onlyHighRisk.value && def.riskLevel !== 'High') return false
    if (q) {
      const hay = `${def.label} ${def.description} ${def.key} ${def.categoryLabel}`.toLowerCase()
      if (!hay.includes(q)) return false
    }
    return true
  })
})

const groupedSections = computed(() => {
  const groups = new Map<string, {
    key: string
    label: string
    items: PermissionDefinitionItem[]
    allowCount: number
    denyCount: number
  }>()
  for (const def of filteredDefinitions.value) {
    let group = groups.get(def.category)
    if (!group) {
      group = { key: def.category, label: def.categoryLabel, items: [], allowCount: 0, denyCount: 0 }
      groups.set(def.category, group)
    }
    group.items.push(def)
    const effect = props.modelValue[def.key]
    if (effect === 'Allow') group.allowCount += 1
    else if (effect === 'Deny') group.denyCount += 1
  }
  return Array.from(groups.values())
})

const allCollapsed = computed(() =>
  !isAutoExpanded.value
  && groupedSections.value.length > 0
  && groupedSections.value.every(g => collapsedCategories.value.has(g.key))
)

function toggleGroup(categoryKey: string) {
  const next = new Set(collapsedCategories.value)
  if (next.has(categoryKey)) next.delete(categoryKey)
  else next.add(categoryKey)
  collapsedCategories.value = next
}

function toggleAllGroups() {
  if (allCollapsed.value) {
    collapsedCategories.value = new Set()
  } else {
    collapsedCategories.value = new Set(groupedSections.value.map(g => g.key))
  }
}

function setRuleEffect(permissionKey: string, effect: PermissionEffect | null) {
  if (props.readonly) return
  const next: Record<string, PermissionEffect> = { ...props.modelValue }
  if (effect === null) {
    delete next[permissionKey]
  } else {
    next[permissionKey] = effect
  }
  emit('update:modelValue', next)
}

function applyGroupEffect(items: PermissionDefinitionItem[], effect: PermissionEffect | null) {
  if (props.readonly) return
  const next: Record<string, PermissionEffect> = { ...props.modelValue }
  for (const item of items) {
    if (effect === null) delete next[item.key]
    else next[item.key] = effect
  }
  emit('update:modelValue', next)
}

function resetFilters() {
  searchQuery.value = ''
  activeCategory.value = '__ALL__'
  onlyConfigured.value = false
  onlyHighRisk.value = false
}

const hasActiveFilters = computed(() =>
  Boolean(searchQuery.value.trim())
  || activeCategory.value !== '__ALL__'
  || onlyConfigured.value
  || onlyHighRisk.value
)
</script>

<template>
  <div class="space-y-4">
    <!-- 筛选工具条 -->
    <div class="space-y-2.5 border-b border-default/60 pb-3.5">
      <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
        <UInput
          v-model="searchQuery"
          icon="i-lucide-search"
          placeholder="搜索权限名称、说明或键名（如 task.edit）"
          size="sm"
          class="min-w-0 flex-1"
        />
        <div class="flex flex-wrap items-center gap-1.5 shrink-0">
          <UButton
            size="xs"
            :color="onlyConfigured ? 'primary' : 'neutral'"
            :variant="onlyConfigured ? 'soft' : 'ghost'"
            label="仅看已配置"
            @click="onlyConfigured = !onlyConfigured"
          />
          <UButton
            size="xs"
            :color="onlyHighRisk ? 'warning' : 'neutral'"
            :variant="onlyHighRisk ? 'soft' : 'ghost'"
            label="仅看高危"
            @click="onlyHighRisk = !onlyHighRisk"
          />
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            :icon="allCollapsed ? 'i-lucide-unfold-vertical' : 'i-lucide-fold-vertical'"
            :label="allCollapsed ? '全部展开' : '全部折叠'"
            :disabled="groupedSections.length === 0 || isAutoExpanded"
            @click="toggleAllGroups"
          />
        </div>
      </div>

      <div class="flex flex-wrap items-center gap-1.5">
        <UButton
          size="xs"
          :color="activeCategory === '__ALL__' ? 'primary' : 'neutral'"
          :variant="activeCategory === '__ALL__' ? 'soft' : 'ghost'"
          :label="`全部 (${definitions.length})`"
          @click="activeCategory = '__ALL__'"
        />
        <UButton
          v-for="cat in categories"
          :key="cat.key"
          size="xs"
          :color="activeCategory === cat.key ? 'primary' : 'neutral'"
          :variant="activeCategory === cat.key ? 'soft' : 'ghost'"
          :label="`${cat.label} (${cat.count})`"
          @click="activeCategory = cat.key"
        />
        <UButton
          v-if="hasActiveFilters"
          size="xs"
          color="neutral"
          variant="link"
          label="清除筛选"
          @click="resetFilters"
        />
      </div>
    </div>

    <!-- 空状态 -->
    <div
      v-if="groupedSections.length === 0"
      class="rounded-lg bg-elevated/30 px-4 py-8 text-center text-xs text-muted space-y-2"
    >
      <p>当前筛选条件下没有匹配的权限项。</p>
      <UButton v-if="hasActiveFilters" size="xs" color="neutral" variant="soft" label="重置筛选" @click="resetFilters" />
    </div>

    <!-- 分组折叠手风琴 -->
    <div v-else class="divide-y divide-default/60">
      <section v-for="group in groupedSections" :key="group.key" class="py-2 first:pt-0">
        <div class="flex flex-wrap items-center justify-between gap-2 py-1.5">
          <button
            type="button"
            class="flex min-w-0 items-center gap-2 text-left"
            @click="toggleGroup(group.key)"
          >
            <UIcon
              :name="isGroupCollapsed(group.key) ? 'i-lucide-chevron-right' : 'i-lucide-chevron-down'"
              class="size-4 shrink-0 text-muted"
            />
            <span class="text-sm font-semibold text-default">{{ group.label }}</span>
            <span class="text-xs text-muted tabular-nums">
              允许 {{ group.allowCount }} / 拒绝 {{ group.denyCount }} / 共 {{ group.items.length }}
            </span>
          </button>

          <div v-if="!readonly" class="flex shrink-0 items-center gap-1">
            <UButton
              size="xs"
              color="success"
              variant="ghost"
              label="全允许"
              @click="applyGroupEffect(group.items, 'Allow')"
            />
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              label="清空本组"
              @click="applyGroupEffect(group.items, null)"
            />
          </div>
        </div>

        <div v-show="!isGroupCollapsed(group.key)" class="divide-y divide-default/40 pl-1 sm:pl-6">
          <div
            v-for="item in group.items"
            :key="item.key"
            class="flex flex-col gap-2.5 py-2.5 sm:flex-row sm:items-center sm:justify-between"
          >
            <div class="min-w-0 space-y-0.5">
              <div class="flex flex-wrap items-center gap-1.5">
                <span class="text-sm font-medium text-default break-words">{{ item.label }}</span>
                <UBadge
                  v-if="item.riskLevel === 'High'"
                  color="warning"
                  variant="subtle"
                  size="xs"
                >
                  高危
                </UBadge>
              </div>
              <p class="text-xs text-muted break-words">{{ item.description }}</p>
              <div class="font-mono text-xs text-muted/80 break-all">{{ item.key }}</div>
            </div>

            <div class="shrink-0">
              <div
                v-if="!readonly"
                class="inline-flex items-center rounded-md bg-elevated/60 p-0.5"
                role="group"
                :aria-label="`${item.label} 规则`"
              >
                <button
                  type="button"
                  class="rounded px-2.5 py-1 text-xs transition-colors"
                  :class="!modelValue[item.key]
                    ? 'bg-default text-default font-medium shadow-xs'
                    : 'text-muted hover:text-default'"
                  @click="setRuleEffect(item.key, null)"
                >
                  默认
                </button>
                <button
                  type="button"
                  class="rounded px-2.5 py-1 text-xs transition-colors"
                  :class="modelValue[item.key] === 'Allow'
                    ? 'bg-success/15 text-success font-medium'
                    : 'text-muted hover:text-default'"
                  @click="setRuleEffect(item.key, 'Allow')"
                >
                  允许
                </button>
                <button
                  type="button"
                  class="rounded px-2.5 py-1 text-xs transition-colors"
                  :class="modelValue[item.key] === 'Deny'
                    ? 'bg-error/15 text-error font-medium'
                    : 'text-muted hover:text-default'"
                  @click="setRuleEffect(item.key, 'Deny')"
                >
                  拒绝
                </button>
              </div>

              <UBadge
                v-else-if="modelValue[item.key] === 'Allow'"
                color="success"
                variant="subtle"
                size="xs"
              >
                允许
              </UBadge>
              <UBadge
                v-else-if="modelValue[item.key] === 'Deny'"
                color="error"
                variant="subtle"
                size="xs"
              >
                拒绝
              </UBadge>
              <span v-else class="text-xs text-muted">未显式配置</span>
            </div>
          </div>
        </div>
      </section>
    </div>
  </div>
</template>
