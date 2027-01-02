<script setup lang="ts">
import type {
  PermissionDefinitionItem,
  PermissionEffect,
  WorkspaceGroupItem
} from '~/types/atlas'

type ProjectRoleKey = 'Viewer' | 'Member' | 'Admin'

const ROLE_COLUMNS: Array<{ key: ProjectRoleKey; label: string }> = [
  { key: 'Viewer', label: '只读' },
  { key: 'Member', label: '协作' },
  { key: 'Admin', label: '管理' }
]

const TASK_ACTOR_SUBJECTS = [
  { id: 'TaskActor:Creator', label: '任务创建者' },
  { id: 'TaskActor:Assignee', label: '任务负责人' }
] as const

const props = defineProps<{
  definitions: PermissionDefinitionItem[]
  ruleMap: Record<string, PermissionEffect>
  groups: WorkspaceGroupItem[]
  readonly: boolean
}>()

const emit = defineEmits<{
  'set-rule': [subjectId: string, permissionKey: string, effect: PermissionEffect | null]
}>()

const searchQuery = ref('')
const activeCategory = ref('__ALL__')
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
  const map = new Map<string, string>()
  for (const d of props.definitions) {
    if (!map.has(d.category)) map.set(d.category, d.categoryLabel)
  }
  return Array.from(map.entries()).map(([key, label]) => ({ key, label }))
})

const groupedSections = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  const groups = new Map<string, { key: string; label: string; items: PermissionDefinitionItem[] }>()
  for (const d of props.definitions) {
    if (activeCategory.value !== '__ALL__' && d.category !== activeCategory.value) continue
    if (onlyHighRisk.value && d.riskLevel !== 'High') continue
    if (q) {
      const hay = `${d.label} ${d.description} ${d.key} ${d.categoryLabel}`.toLowerCase()
      if (!hay.includes(q)) continue
    }
    let g = groups.get(d.category)
    if (!g) {
      g = { key: d.category, label: d.categoryLabel, items: [] }
      groups.set(d.category, g)
    }
    g.items.push(d)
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

function ruleEntryKey(subjectId: string, permissionKey: string): string {
  return `${subjectId}||${permissionKey}`
}

function getEffect(subjectId: string, permissionKey: string): PermissionEffect | null {
  return props.ruleMap[ruleEntryKey(subjectId, permissionKey)] ?? null
}

function getRoleEffect(role: ProjectRoleKey, permissionKey: string): PermissionEffect | null {
  return getEffect(`ProjectRole:${role}`, permissionKey)
}

function cycleRoleEffect(role: ProjectRoleKey, permissionKey: string) {
  if (props.readonly) return
  const current = getRoleEffect(role, permissionKey)
  const next: PermissionEffect | null = current === null
    ? 'Allow'
    : current === 'Allow'
      ? 'Deny'
      : null
  emit('set-rule', `ProjectRole:${role}`, permissionKey, next)
}

function getGroupRoleSummary(items: PermissionDefinitionItem[], role: ProjectRoleKey): string {
  let allow = 0
  let deny = 0
  for (const item of items) {
    const effect = getRoleEffect(role, item.key)
    if (effect === 'Allow') allow += 1
    else if (effect === 'Deny') deny += 1
  }
  if (allow > 0 && deny > 0) return `允 ${allow} · 拒 ${deny}`
  if (allow > 0) return `允 ${allow}`
  if (deny > 0) return `拒 ${deny}`
  return '—'
}

function getSpecialSummary(permissionKey: string): string {
  const parts: string[] = []
  const creator = getEffect('TaskActor:Creator', permissionKey)
  if (creator) parts.push(`创建者:${creator === 'Allow' ? '允' : '拒'}`)
  const assignee = getEffect('TaskActor:Assignee', permissionKey)
  if (assignee) parts.push(`负责人:${assignee === 'Allow' ? '允' : '拒'}`)
  let groupAllow = 0
  let groupDeny = 0
  for (const [k, effect] of Object.entries(props.ruleMap)) {
    if (k.startsWith('Group:') && k.endsWith(`||${permissionKey}`)) {
      if (effect === 'Allow') groupAllow += 1
      else groupDeny += 1
    }
  }
  if (groupAllow > 0 || groupDeny > 0) {
    parts.push(`组:+${groupAllow}/-${groupDeny}`)
  }
  return parts.join(' · ')
}

function resetFilters() {
  searchQuery.value = ''
  activeCategory.value = '__ALL__'
  onlyHighRisk.value = false
}

const hasActiveFilters = computed(() =>
  Boolean(searchQuery.value.trim()) || activeCategory.value !== '__ALL__' || onlyHighRisk.value
)
</script>

<template>
  <div class="space-y-4">
    <div class="space-y-2.5 border-b border-default/60 pb-3.5">
      <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
        <UInput
          v-model="searchQuery"
          icon="i-lucide-search"
          placeholder="搜索权限名称或键名"
          size="sm"
          class="min-w-0 flex-1"
        />
        <div class="flex flex-wrap items-center gap-1.5 shrink-0">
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
          label="全部"
          @click="activeCategory = '__ALL__'"
        />
        <UButton
          v-for="cat in categories"
          :key="cat.key"
          size="xs"
          :color="activeCategory === cat.key ? 'primary' : 'neutral'"
          :variant="activeCategory === cat.key ? 'soft' : 'ghost'"
          :label="cat.label"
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

      <p v-if="!readonly" class="text-xs text-muted">
        点击角色单元格循环切换（默认 → 允许 → 拒绝）；点击「特例与用户组」可现场编辑任务身份与用户组规则。
      </p>
    </div>

    <div
      v-if="groupedSections.length === 0"
      class="rounded-lg bg-elevated/30 px-4 py-8 text-center text-xs text-muted space-y-2"
    >
      <p>当前筛选条件下没有匹配的权限项。</p>
      <UButton v-if="hasActiveFilters" size="xs" color="neutral" variant="soft" label="重置筛选" @click="resetFilters" />
    </div>

    <div v-else class="overflow-x-auto">
      <table class="w-full min-w-[580px] border-collapse text-xs">
        <thead>
          <tr class="border-b border-default text-left text-muted">
            <th class="sticky left-0 z-10 bg-default py-2 pr-3 font-medium">权限项</th>
            <th
              v-for="col in ROLE_COLUMNS"
              :key="col.key"
              class="w-24 py-2 px-2 text-center font-medium"
            >
              <div>{{ col.label }}</div>
              <div class="font-mono font-normal text-muted/80">{{ col.key }}</div>
            </th>
            <th class="w-44 py-2 pl-2 text-right font-medium">特例与用户组</th>
          </tr>
        </thead>
        <tbody>
          <template v-for="group in groupedSections" :key="group.key">
            <tr class="border-b border-default/60 bg-elevated/40">
              <td class="sticky left-0 z-10 bg-elevated py-2 px-2">
                <button
                  type="button"
                  class="flex items-center gap-1.5 text-left font-semibold text-default"
                  @click="toggleGroup(group.key)"
                >
                  <UIcon
                    :name="isGroupCollapsed(group.key) ? 'i-lucide-chevron-right' : 'i-lucide-chevron-down'"
                    class="size-3.5 shrink-0 text-muted"
                  />
                  <span>{{ group.label }}</span>
                  <span class="font-normal text-muted tabular-nums">({{ group.items.length }})</span>
                </button>
              </td>
              <td
                v-for="col in ROLE_COLUMNS"
                :key="col.key"
                class="py-2 px-2 text-center text-muted tabular-nums"
              >
                {{ getGroupRoleSummary(group.items, col.key) }}
              </td>
              <td class="py-2 pl-2 text-right text-muted">
                <button
                  type="button"
                  class="text-xs text-muted hover:text-default"
                  @click="toggleGroup(group.key)"
                >
                  {{ isGroupCollapsed(group.key) ? '展开' : '收起' }}
                </button>
              </td>
            </tr>

            <tr
              v-for="item in group.items"
              v-show="!isGroupCollapsed(group.key)"
              :key="item.key"
              class="border-b border-default/40"
            >
              <td class="sticky left-0 z-10 bg-default py-2 pr-3">
                <div class="flex flex-wrap items-center gap-1.5">
                  <span class="font-medium text-default">{{ item.label }}</span>
                  <UBadge v-if="item.riskLevel === 'High'" color="warning" variant="subtle" size="xs">高危</UBadge>
                </div>
                <div class="font-mono text-xs text-muted/80">{{ item.key }}</div>
              </td>

              <td
                v-for="col in ROLE_COLUMNS"
                :key="col.key"
                class="py-2 px-2 text-center"
              >
                <button
                  v-if="!readonly"
                  type="button"
                  class="inline-flex min-h-7 min-w-14 items-center justify-center rounded-md px-2 py-1 text-xs transition-colors"
                  :class="getRoleEffect(col.key, item.key) === 'Allow'
                    ? 'bg-success/15 text-success font-medium hover:bg-success/25'
                    : getRoleEffect(col.key, item.key) === 'Deny'
                      ? 'bg-error/15 text-error font-medium hover:bg-error/25'
                      : 'border border-dashed border-transparent text-muted hover:border-default/80 hover:bg-elevated hover:text-default'"
                  :aria-label="`${item.label} - ${col.label}（点击切换）`"
                  @click="cycleRoleEffect(col.key, item.key)"
                >
                  {{ getRoleEffect(col.key, item.key) === 'Allow' ? '允许' : getRoleEffect(col.key, item.key) === 'Deny' ? '拒绝' : '—' }}
                </button>
                <template v-else>
                  <UBadge v-if="getRoleEffect(col.key, item.key) === 'Allow'" color="success" variant="subtle" size="xs">允许</UBadge>
                  <UBadge v-else-if="getRoleEffect(col.key, item.key) === 'Deny'" color="error" variant="subtle" size="xs">拒绝</UBadge>
                  <span v-else class="text-muted">—</span>
                </template>
              </td>

              <td class="py-2 pl-2 text-right">
                <UPopover v-if="!readonly" :content="{ align: 'end', sideOffset: 6 }">
                  <button
                    type="button"
                    class="inline-flex min-h-7 items-center justify-end rounded-md px-2 py-1 text-xs transition-colors hover:bg-elevated"
                    :class="getSpecialSummary(item.key) ? 'text-default font-medium' : 'text-muted hover:text-default'"
                  >
                    {{ getSpecialSummary(item.key) || '+ 配置' }}
                  </button>

                  <template #content>
                    <div class="w-72 space-y-3 p-3 text-xs">
                      <div class="space-y-0.5 border-b border-default/60 pb-2">
                        <div class="font-semibold text-default">{{ item.label }}</div>
                        <div class="text-muted">配置任务参与身份与用户组规则</div>
                      </div>

                      <div class="space-y-2">
                        <div class="font-medium text-muted">任务参与身份</div>
                        <div
                          v-for="actor in TASK_ACTOR_SUBJECTS"
                          :key="actor.id"
                          class="flex items-center justify-between gap-2"
                        >
                          <span class="text-default">{{ actor.label }}</span>
                          <div class="inline-flex items-center rounded-md bg-elevated/60 p-0.5">
                            <button
                              type="button"
                              class="rounded px-2 py-0.5 text-xs transition-colors"
                              :class="!getEffect(actor.id, item.key) ? 'bg-default text-default font-medium shadow-xs' : 'text-muted hover:text-default'"
                              @click="emit('set-rule', actor.id, item.key, null)"
                            >
                              默认
                            </button>
                            <button
                              type="button"
                              class="rounded px-2 py-0.5 text-xs transition-colors"
                              :class="getEffect(actor.id, item.key) === 'Allow' ? 'bg-success/15 text-success font-medium' : 'text-muted hover:text-default'"
                              @click="emit('set-rule', actor.id, item.key, 'Allow')"
                            >
                              允许
                            </button>
                            <button
                              type="button"
                              class="rounded px-2 py-0.5 text-xs transition-colors"
                              :class="getEffect(actor.id, item.key) === 'Deny' ? 'bg-error/15 text-error font-medium' : 'text-muted hover:text-default'"
                              @click="emit('set-rule', actor.id, item.key, 'Deny')"
                            >
                              拒绝
                            </button>
                          </div>
                        </div>
                      </div>

                      <div class="space-y-2 border-t border-default/60 pt-2">
                        <div class="font-medium text-muted">工作区用户组</div>
                        <p v-if="groups.length === 0" class="text-muted">
                          暂无用户组，可在「成员与角色」中创建。
                        </p>
                        <div
                          v-for="g in groups"
                          :key="g.id"
                          class="flex items-center justify-between gap-2"
                        >
                          <span class="min-w-0 truncate text-default">{{ g.name }}</span>
                          <div class="inline-flex shrink-0 items-center rounded-md bg-elevated/60 p-0.5">
                            <button
                              type="button"
                              class="rounded px-2 py-0.5 text-xs transition-colors"
                              :class="!getEffect(`Group:${g.id}`, item.key) ? 'bg-default text-default font-medium shadow-xs' : 'text-muted hover:text-default'"
                              @click="emit('set-rule', `Group:${g.id}`, item.key, null)"
                            >
                              默认
                            </button>
                            <button
                              type="button"
                              class="rounded px-2 py-0.5 text-xs transition-colors"
                              :class="getEffect(`Group:${g.id}`, item.key) === 'Allow' ? 'bg-success/15 text-success font-medium' : 'text-muted hover:text-default'"
                              @click="emit('set-rule', `Group:${g.id}`, item.key, 'Allow')"
                            >
                              允许
                            </button>
                            <button
                              type="button"
                              class="rounded px-2 py-0.5 text-xs transition-colors"
                              :class="getEffect(`Group:${g.id}`, item.key) === 'Deny' ? 'bg-error/15 text-error font-medium' : 'text-muted hover:text-default'"
                              @click="emit('set-rule', `Group:${g.id}`, item.key, 'Deny')"
                            >
                              拒绝
                            </button>
                          </div>
                        </div>
                      </div>
                    </div>
                  </template>
                </UPopover>

                <span v-else class="text-muted">
                  {{ getSpecialSummary(item.key) || '—' }}
                </span>
              </td>
            </tr>
          </template>
        </tbody>
      </table>
    </div>
  </div>
</template>
