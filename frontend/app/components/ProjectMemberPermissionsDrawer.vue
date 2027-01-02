<script setup lang="ts">
import {
  ACL_ROLE_LABELS,
  type AclRole,
  type PermissionEffect,
  type ProjectPermissionExplain,
  type ProjectPermissionExplainItem,
  type ProjectPermissionOverrideInput
} from '~/types/atlas'

interface OverrideDraft {
  effect: PermissionEffect | null
  reason: string
}

export interface DrawerMemberOption {
  id: string
  displayName: string
  kind?: 'Human' | 'Agent' | null
}

const props = defineProps<{
  open: boolean
  projectId: string
  projectName: string
  principalId: string | null
  principalName: string
  members?: DrawerMemberOption[]
  canManage: boolean
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  'update:principalId': [value: string]
  updated: []
}>()

const api = useAtlasApi()
const toast = useToast()

const loading = ref(false)
const loadError = ref<string | null>(null)
const saving = ref(false)
const explain = ref<ProjectPermissionExplain | null>(null)

const drafts = ref<Record<string, OverrideDraft>>({})
const searchQuery = ref('')
const activeCategory = ref('__ALL__')
const onlyOverridden = ref(false)
const onlyDenied = ref(false)
const onlyHighRisk = ref(false)
const collapsedCategories = ref<Set<string>>(new Set())

const memberSelectItems = computed(() =>
  (props.members ?? []).map(m => ({
    label: m.kind === 'Agent' ? `${m.displayName} (Agent)` : m.displayName,
    value: m.id
  }))
)

const displayPrincipalName = computed(() => {
  if (props.principalId && props.members?.length) {
    const matched = props.members.find(m => m.id === props.principalId)
    if (matched) return matched.displayName
  }
  return props.principalName
})

const effectiveRoleLabel = computed(() => {
  const role = explain.value?.effectiveProjectRole
  if (!role) return '无显式角色'
  return ACL_ROLE_LABELS[role as AclRole] ?? role
})

const readonlyMode = computed(() =>
  !props.canManage
  || Boolean(explain.value?.isPrivateGuardActive)
  || Boolean(explain.value?.isProjectOwner)
)

function hydrateDrafts(data: ProjectPermissionExplain) {
  const next: Record<string, OverrideDraft> = {}
  for (const item of data.items) {
    next[item.permissionKey] = {
      effect: item.overrideEffect ?? null,
      reason: item.overrideReason ?? ''
    }
  }
  drafts.value = next
}

async function loadExplain() {
  if (!props.projectId || !props.principalId) return
  loading.value = true
  loadError.value = null
  try {
    const res = await api.explainProjectPermissions(props.projectId, props.principalId)
    explain.value = res
    hydrateDrafts(res)
  } catch (err) {
    explain.value = null
    loadError.value = err instanceof Error ? err.message : '加载权限诊断失败'
  } finally {
    loading.value = false
  }
}

watch(
  () => [props.open, props.projectId, props.principalId],
  ([isOpen, projId, pid], prev) => {
    if (isOpen && projId && pid) {
      const openedFresh = !prev?.[0] || prev?.[1] !== projId
      if (openedFresh) {
        searchQuery.value = ''
        activeCategory.value = '__ALL__'
        onlyOverridden.value = false
        onlyDenied.value = false
        onlyHighRisk.value = false
      }
      void loadExplain()
    }
  }
)

const categories = computed(() => {
  const map = new Map<string, string>()
  for (const item of explain.value?.items ?? []) {
    if (!map.has(item.category)) map.set(item.category, item.categoryLabel)
  }
  return Array.from(map.entries()).map(([key, label]) => ({ key, label }))
})

function effectiveAllowed(item: ProjectPermissionExplainItem): boolean {
  if (explain.value?.isPrivateGuardActive || explain.value?.isProjectOwner) {
    return item.allowed
  }
  const d = drafts.value[item.permissionKey]
  if (d?.effect === 'Allow') return true
  if (d?.effect === 'Deny') return false
  return item.inheritedAllowed
}

const filteredItems = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return (explain.value?.items ?? []).filter((item) => {
    if (activeCategory.value !== '__ALL__' && item.category !== activeCategory.value) return false
    if (onlyOverridden.value && !drafts.value[item.permissionKey]?.effect) return false
    if (onlyDenied.value && effectiveAllowed(item)) return false
    if (onlyHighRisk.value && item.riskLevel !== 'High') return false
    if (q) {
      const hay = `${item.label} ${item.description} ${item.permissionKey} ${item.inheritedReason}`.toLowerCase()
      if (!hay.includes(q)) return false
    }
    return true
  })
})

const groupedSections = computed(() => {
  const map = new Map<string, { key: string; label: string; items: ProjectPermissionExplainItem[] }>()
  for (const item of filteredItems.value) {
    let g = map.get(item.category)
    if (!g) {
      g = { key: item.category, label: item.categoryLabel, items: [] }
      map.set(item.category, g)
    }
    g.items.push(item)
  }
  return Array.from(map.values())
})

const pendingOverrideCount = computed(() =>
  Object.values(drafts.value).filter(d => d.effect !== null).length
)

function setOverrideEffect(permissionKey: string, effect: PermissionEffect | null) {
  if (readonlyMode.value) return
  const prev = drafts.value[permissionKey] ?? { effect: null, reason: '' }
  drafts.value = {
    ...drafts.value,
    [permissionKey]: { effect, reason: effect ? prev.reason : '' }
  }
}

function setOverrideReason(permissionKey: string, reason: string) {
  if (readonlyMode.value) return
  const prev = drafts.value[permissionKey] ?? { effect: null, reason: '' }
  drafts.value = {
    ...drafts.value,
    [permissionKey]: { ...prev, reason }
  }
}

function clearAllOverrides() {
  if (readonlyMode.value) return
  const next: Record<string, OverrideDraft> = {}
  for (const k of Object.keys(drafts.value)) {
    next[k] = { effect: null, reason: '' }
  }
  drafts.value = next
}

function toggleGroup(categoryKey: string) {
  const next = new Set(collapsedCategories.value)
  if (next.has(categoryKey)) next.delete(categoryKey)
  else next.add(categoryKey)
  collapsedCategories.value = next
}

function handleSwitchMember(nextId: string) {
  if (!nextId || nextId === props.principalId) return
  emit('update:principalId', nextId)
}

async function handleSave() {
  if (readonlyMode.value || !props.principalId || saving.value) return
  saving.value = true
  try {
    const payload: ProjectPermissionOverrideInput[] = []
    for (const [permissionKey, d] of Object.entries(drafts.value)) {
      if (d.effect) {
        payload.push({
          permissionKey,
          effect: d.effect,
          reason: d.reason.trim() || null
        })
      }
    }
    await api.replaceProjectUserOverrides(props.projectId, props.principalId, payload)
    toast.add({ title: `已保存 ${displayPrincipalName.value} 的个人权限覆盖`, color: 'success' })
    await loadExplain()
    emit('updated')
  } catch (err) {
    toast.add({
      title: '保存个人权限覆盖失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <USlideover
    :open="open"
    :title="`细粒度权限 · ${displayPrincipalName}`"
    :description="`项目「${projectName}」的继承链路诊断与个人特例覆盖`"
    :ui="{ content: 'sm:max-w-2xl' }"
    @update:open="(val) => emit('update:open', val)"
  >
    <template #body>
      <div class="space-y-4 pb-6">
        <div
          v-if="memberSelectItems.length > 1"
          class="flex items-center gap-2 border-b border-default/60 pb-3"
        >
          <span class="shrink-0 text-xs text-muted">切换成员</span>
          <USelect
            :model-value="principalId ?? undefined"
            :items="memberSelectItems"
            size="sm"
            class="min-w-0 flex-1 sm:max-w-xs"
            @update:model-value="(val) => handleSwitchMember(String(val ?? ''))"
          />
        </div>

        <UAlert v-if="loadError" color="error" variant="subtle" icon="i-lucide-alert-circle" :title="loadError" />

        <div v-if="loading && !explain" class="space-y-2.5">
          <USkeleton class="h-16 w-full rounded-lg" />
          <USkeleton v-for="n in 4" :key="n" class="h-14 w-full rounded-lg" />
        </div>

        <template v-else-if="explain">
          <!-- 上下文元信息 -->
          <div class="flex flex-wrap items-center gap-x-4 gap-y-1.5 border-b border-default/60 pb-3 text-xs text-muted">
            <span>
              生效方案：<strong class="font-medium text-default">{{ explain.effectiveSchemeName }}</strong>
            </span>
            <span>
              项目角色：<strong class="font-medium text-default">{{ effectiveRoleLabel }}</strong>
            </span>
            <div v-if="explain.memberGroupNames.length > 0" class="flex flex-wrap items-center gap-1.5">
              <span>所属组：</span>
              <UBadge
                v-for="gName in explain.memberGroupNames"
                :key="gName"
                color="primary"
                variant="subtle"
                size="xs"
              >
                {{ gName }}
              </UBadge>
            </div>
          </div>

          <UAlert
            v-if="explain.isPrivateGuardActive"
            color="warning"
            variant="subtle"
            icon="i-lucide-shield-alert"
            title="当前项目为「仅自己可见」，隐私硬护栏已生效：除项目所有者外一律不可访问，且无法通过个人覆盖绕过。"
          />
          <UAlert
            v-else-if="explain.isProjectOwner"
            color="info"
            variant="subtle"
            icon="i-lucide-crown"
            title="该用户是项目所有者，恒拥有全部项目权限，无需配置个人覆盖。"
          />

          <!-- 筛选工具条 -->
          <div class="space-y-2 border-b border-default/60 pb-3">
            <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
              <UInput
                v-model="searchQuery"
                icon="i-lucide-search"
                placeholder="筛选权限名称、键名或继承原因"
                size="sm"
                class="min-w-0 flex-1"
              />
              <div class="flex flex-wrap items-center gap-1.5 shrink-0">
                <UButton
                  size="xs"
                  :color="onlyOverridden ? 'primary' : 'neutral'"
                  :variant="onlyOverridden ? 'soft' : 'ghost'"
                  label="仅看覆盖项"
                  @click="onlyOverridden = !onlyOverridden"
                />
                <UButton
                  size="xs"
                  :color="onlyDenied ? 'error' : 'neutral'"
                  :variant="onlyDenied ? 'soft' : 'ghost'"
                  label="仅看拒绝"
                  @click="onlyDenied = !onlyDenied"
                />
                <UButton
                  size="xs"
                  :color="onlyHighRisk ? 'warning' : 'neutral'"
                  :variant="onlyHighRisk ? 'soft' : 'ghost'"
                  label="高危"
                  @click="onlyHighRisk = !onlyHighRisk"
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
            </div>
          </div>

          <div v-if="groupedSections.length === 0" class="rounded-lg bg-elevated/30 px-4 py-8 text-center text-xs text-muted">
            没有匹配的权限项
          </div>

          <!-- 分组折叠清单 -->
          <div v-else class="divide-y divide-default/60">
            <section v-for="group in groupedSections" :key="group.key" class="py-2 first:pt-0">
              <button
                type="button"
                class="flex w-full items-center gap-2 py-1.5 text-left"
                @click="toggleGroup(group.key)"
              >
                <UIcon
                  :name="collapsedCategories.has(group.key) ? 'i-lucide-chevron-right' : 'i-lucide-chevron-down'"
                  class="size-4 shrink-0 text-muted"
                />
                <span class="text-sm font-semibold text-default">{{ group.label }}</span>
                <span class="text-xs text-muted tabular-nums">{{ group.items.length }} 项</span>
              </button>

              <div v-show="!collapsedCategories.has(group.key)" class="divide-y divide-default/40 pl-1 sm:pl-6">
                <div
                  v-for="item in group.items"
                  :key="item.permissionKey"
                  class="space-y-2 py-3"
                >
                  <div class="flex flex-col gap-2 sm:flex-row sm:items-start sm:justify-between">
                    <div class="min-w-0 space-y-1">
                      <div class="flex flex-wrap items-center gap-1.5">
                        <span class="text-sm font-medium text-default break-words">{{ item.label }}</span>
                        <UBadge :color="effectiveAllowed(item) ? 'success' : 'error'" variant="subtle" size="xs">
                          {{ effectiveAllowed(item) ? '允许' : '拒绝' }}
                        </UBadge>
                        <UBadge v-if="drafts[item.permissionKey]?.effect" color="primary" variant="soft" size="xs">
                          已覆盖
                        </UBadge>
                        <UBadge v-if="item.riskLevel === 'High'" color="warning" variant="subtle" size="xs">
                          高危
                        </UBadge>
                      </div>
                      <p class="text-xs text-muted break-words">
                        继承：{{ item.inheritedAllowed ? '允许' : '拒绝' }} · {{ item.inheritedReason }}
                      </p>
                      <div v-if="item.matchedGroups.length > 0" class="flex flex-wrap items-center gap-1.5">
                        <UBadge
                          v-for="gn in item.matchedGroups"
                          :key="gn"
                          color="neutral"
                          variant="soft"
                          size="xs"
                        >
                          命中组：{{ gn }}
                        </UBadge>
                      </div>
                    </div>

                    <div v-if="!readonlyMode" class="shrink-0">
                      <div class="inline-flex items-center rounded-md bg-elevated/60 p-0.5">
                        <button
                          type="button"
                          class="rounded px-2 py-1 text-xs transition-colors"
                          :class="!drafts[item.permissionKey]?.effect
                            ? 'bg-default text-default font-medium shadow-xs'
                            : 'text-muted hover:text-default'"
                          @click="setOverrideEffect(item.permissionKey, null)"
                        >
                          继承默认
                        </button>
                        <button
                          type="button"
                          class="rounded px-2 py-1 text-xs transition-colors"
                          :class="drafts[item.permissionKey]?.effect === 'Allow'
                            ? 'bg-success/15 text-success font-medium'
                            : 'text-muted hover:text-default'"
                          @click="setOverrideEffect(item.permissionKey, 'Allow')"
                        >
                          覆盖允许
                        </button>
                        <button
                          type="button"
                          class="rounded px-2 py-1 text-xs transition-colors"
                          :class="drafts[item.permissionKey]?.effect === 'Deny'
                            ? 'bg-error/15 text-error font-medium'
                            : 'text-muted hover:text-default'"
                          @click="setOverrideEffect(item.permissionKey, 'Deny')"
                        >
                          覆盖拒绝
                        </button>
                      </div>
                    </div>
                  </div>

                  <UInput
                    v-if="!readonlyMode && drafts[item.permissionKey]?.effect"
                    :model-value="drafts[item.permissionKey]?.reason ?? ''"
                    size="xs"
                    placeholder="填写原因备注（可选，会写入变更记录）"
                    class="w-full"
                    @update:model-value="(v) => setOverrideReason(item.permissionKey, String(v ?? ''))"
                  />
                  <p
                    v-else-if="item.overrideReason"
                    class="text-xs text-muted break-words"
                  >
                    覆盖备注：{{ item.overrideReason }}
                  </p>
                </div>
              </div>
            </section>
          </div>
        </template>
      </div>
    </template>

    <template v-if="explain && !readonlyMode" #footer>
      <div class="flex w-full flex-wrap items-center justify-between gap-2">
        <span class="text-xs text-muted tabular-nums">
          当前已配置 {{ pendingOverrideCount }} 条个人覆盖
        </span>
        <div class="flex items-center gap-2">
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            label="清除全部覆盖"
            :disabled="pendingOverrideCount === 0 || saving"
            @click="clearAllOverrides"
          />
          <UButton
            size="sm"
            color="primary"
            label="保存覆盖"
            :loading="saving"
            @click="handleSave"
          />
        </div>
      </div>
    </template>
  </USlideover>
</template>
