<script setup lang="ts">
import type {
  PermissionDefinitionItem,
  PermissionEffect,
  PermissionSchemeItem,
  PermissionSchemeRuleInput,
  PermissionSubjectType,
  WorkspaceGroupItem
} from '~/types/atlas'

interface SubjectTarget {
  id: string
  subjectType: PermissionSubjectType
  subjectKey: string | null
  subjectPrincipalId: string | null
  label: string
  desc?: string
}

const props = defineProps<{
  workspaceId: string
  scheme: PermissionSchemeItem
  definitions: PermissionDefinitionItem[]
  groups: WorkspaceGroupItem[]
  canManage: boolean
}>()

const emit = defineEmits<{
  saved: [updated: PermissionSchemeItem]
  clone: [scheme: PermissionSchemeItem]
  setDefault: [scheme: PermissionSchemeItem]
  deleted: [schemeId: string]
}>()

const api = useAtlasApi()
const toast = useToast()

const readonlyMode = computed(() => props.scheme.isSystem || !props.canManage)
const viewMode = ref<'subject' | 'overview'>('subject')

const nameDraft = ref('')
const descDraft = ref('')
const ruleMap = ref<Record<string, PermissionEffect>>({})
const selectedSubjectId = ref<string>('ProjectRole:Member')

const saving = ref(false)
const deleting = ref(false)
const confirmDelete = ref(false)

const overviewSearch = ref('')
const overviewCategory = ref('__ALL__')
const overviewOnlyHighRisk = ref(false)

function subjectIdOf(
  subjectType: PermissionSubjectType,
  subjectKey: string | null,
  subjectPrincipalId: string | null
): string {
  if (subjectType === 'Group' && subjectPrincipalId) {
    return `Group:${subjectPrincipalId}`
  }
  return `${subjectType}:${subjectKey ?? ''}`
}

function ruleEntryKey(subjectId: string, permissionKey: string): string {
  return `${subjectId}||${permissionKey}`
}

const projectRoleTargets: SubjectTarget[] = [
  { id: 'ProjectRole:Viewer', subjectType: 'ProjectRole', subjectKey: 'Viewer', subjectPrincipalId: null, label: 'Viewer · 只读' },
  { id: 'ProjectRole:Member', subjectType: 'ProjectRole', subjectKey: 'Member', subjectPrincipalId: null, label: 'Member · 协作' },
  { id: 'ProjectRole:Admin', subjectType: 'ProjectRole', subjectKey: 'Admin', subjectPrincipalId: null, label: 'Admin · 管理' }
]

const taskActorTargets: SubjectTarget[] = [
  { id: 'TaskActor:Creator', subjectType: 'TaskActor', subjectKey: 'Creator', subjectPrincipalId: null, label: '任务创建者' },
  { id: 'TaskActor:Assignee', subjectType: 'TaskActor', subjectKey: 'Assignee', subjectPrincipalId: null, label: '任务负责人' }
]

const groupTargets = computed<SubjectTarget[]>(() =>
  props.groups.map(g => ({
    id: `Group:${g.id}`,
    subjectType: 'Group' as const,
    subjectKey: null,
    subjectPrincipalId: g.id,
    label: g.name,
    desc: `${g.memberCount} 名成员`
  }))
)

const allTargets = computed<SubjectTarget[]>(() => [
  ...projectRoleTargets,
  ...taskActorTargets,
  ...groupTargets.value
])

function hydrateFromScheme(scheme: PermissionSchemeItem) {
  nameDraft.value = scheme.name
  descDraft.value = scheme.description ?? ''
  const next: Record<string, PermissionEffect> = {}
  for (const r of scheme.rules ?? []) {
    const sid = subjectIdOf(r.subjectType, r.subjectKey, r.subjectPrincipalId)
    next[ruleEntryKey(sid, r.permissionKey)] = r.effect
  }
  ruleMap.value = next
  confirmDelete.value = false
  if (!allTargets.value.some(t => t.id === selectedSubjectId.value)) {
    selectedSubjectId.value = 'ProjectRole:Member'
  }
}

watch(() => props.scheme, hydrateFromScheme, { immediate: true })

function countRulesForSubject(subjectId: string): number {
  const prefix = `${subjectId}||`
  let count = 0
  for (const k of Object.keys(ruleMap.value)) {
    if (k.startsWith(prefix)) count += 1
  }
  return count
}

const currentSubjectEffects = computed<Record<string, PermissionEffect>>(() => {
  const prefix = `${selectedSubjectId.value}||`
  const out: Record<string, PermissionEffect> = {}
  for (const [k, effect] of Object.entries(ruleMap.value)) {
    if (k.startsWith(prefix)) {
      out[k.slice(prefix.length)] = effect
    }
  }
  return out
})

function updateCurrentSubjectEffects(nextEffects: Record<string, PermissionEffect>) {
  if (readonlyMode.value) return
  const prefix = `${selectedSubjectId.value}||`
  const next: Record<string, PermissionEffect> = {}
  for (const [k, v] of Object.entries(ruleMap.value)) {
    if (!k.startsWith(prefix)) next[k] = v
  }
  for (const [permKey, effect] of Object.entries(nextEffects)) {
    next[`${prefix}${permKey}`] = effect
  }
  ruleMap.value = next
}

const totalRuleCount = computed(() => Object.keys(ruleMap.value).length)

const overviewCategories = computed(() => {
  const map = new Map<string, string>()
  for (const d of props.definitions) {
    if (!map.has(d.category)) map.set(d.category, d.categoryLabel)
  }
  return Array.from(map.entries()).map(([key, label]) => ({ key, label }))
})

const overviewGrouped = computed(() => {
  const q = overviewSearch.value.trim().toLowerCase()
  const groups = new Map<string, { key: string; label: string; items: PermissionDefinitionItem[] }>()
  for (const d of props.definitions) {
    if (overviewCategory.value !== '__ALL__' && d.category !== overviewCategory.value) continue
    if (overviewOnlyHighRisk.value && d.riskLevel !== 'High') continue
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

function getRoleEffect(role: 'Viewer' | 'Member' | 'Admin', permKey: string): PermissionEffect | null {
  return ruleMap.value[ruleEntryKey(`ProjectRole:${role}`, permKey)] ?? null
}

function getSpecialSummary(permKey: string): string {
  const parts: string[] = []
  const creator = ruleMap.value[ruleEntryKey('TaskActor:Creator', permKey)]
  if (creator) parts.push(`创建者:${creator === 'Allow' ? '允' : '拒'}`)
  const assignee = ruleMap.value[ruleEntryKey('TaskActor:Assignee', permKey)]
  if (assignee) parts.push(`负责人:${assignee === 'Allow' ? '允' : '拒'}`)
  let groupAllow = 0
  let groupDeny = 0
  for (const [k, effect] of Object.entries(ruleMap.value)) {
    if (k.startsWith('Group:') && k.endsWith(`||${permKey}`)) {
      if (effect === 'Allow') groupAllow += 1
      else groupDeny += 1
    }
  }
  if (groupAllow > 0 || groupDeny > 0) {
    parts.push(`组:+${groupAllow}/-${groupDeny}`)
  }
  return parts.length > 0 ? parts.join(' · ') : '—'
}

function serializeRules(): PermissionSchemeRuleInput[] {
  const list: PermissionSchemeRuleInput[] = []
  const groupIdSet = new Set(props.groups.map(g => g.id))

  for (const [entryKey, effect] of Object.entries(ruleMap.value)) {
    const idx = entryKey.indexOf('||')
    if (idx <= 0) continue
    const subjectId = entryKey.slice(0, idx)
    const permissionKey = entryKey.slice(idx + 2)
    const colon = subjectId.indexOf(':')
    if (colon <= 0) continue
    const typeRaw = subjectId.slice(0, colon) as PermissionSubjectType
    const rest = subjectId.slice(colon + 1)

    if (typeRaw === 'Group') {
      if (!groupIdSet.has(rest) && !props.scheme.rules.some(r => r.subjectPrincipalId === rest)) {
        continue
      }
      list.push({
        permissionKey,
        subjectType: 'Group',
        subjectKey: null,
        subjectPrincipalId: rest,
        effect
      })
    } else {
      list.push({
        permissionKey,
        subjectType: typeRaw,
        subjectKey: rest,
        subjectPrincipalId: null,
        effect
      })
    }
  }
  return list
}

async function handleSave() {
  if (readonlyMode.value || saving.value) return
  const name = nameDraft.value.trim()
  if (!name) {
    toast.add({ title: '方案名称不能为空', color: 'warning' })
    return
  }
  saving.value = true
  try {
    const updated = await api.updatePermissionScheme(props.workspaceId, props.scheme.id, {
      name,
      description: descDraft.value.trim() || null,
      rules: serializeRules()
    })
    toast.add({ title: `已保存权限方案「${updated.name}」`, color: 'success' })
    emit('saved', updated)
  } catch (err) {
    toast.add({
      title: '保存权限方案失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}

async function handleDelete() {
  if (readonlyMode.value || deleting.value) return
  deleting.value = true
  try {
    await api.deletePermissionScheme(props.workspaceId, props.scheme.id)
    toast.add({ title: `已删除权限方案「${props.scheme.name}」`, color: 'neutral' })
    emit('deleted', props.scheme.id)
  } catch (err) {
    toast.add({
      title: '删除权限方案失败',
      description: err instanceof Error ? err.message : '方案可能仍被项目绑定',
      color: 'error'
    })
  } finally {
    deleting.value = false
    confirmDelete.value = false
  }
}
</script>

<template>
  <div class="space-y-5">
    <!-- 方案信息与操作栏 -->
    <div class="space-y-3 border-b border-default/60 pb-4">
      <div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div class="min-w-0 flex-1 space-y-2">
          <div class="flex flex-wrap items-center gap-2">
            <h2 v-if="readonlyMode" class="text-base font-semibold text-default break-words">
              {{ scheme.name }}
            </h2>
            <UInput
              v-else
              v-model="nameDraft"
              size="sm"
              placeholder="权限方案名称"
              class="w-full sm:max-w-xs"
            />
            <UBadge v-if="scheme.isSystem" color="neutral" variant="subtle" size="xs">系统预设</UBadge>
            <UBadge v-if="scheme.isDefaultForWorkspace" color="success" variant="subtle" size="xs">工作区默认</UBadge>
            <UBadge color="info" variant="subtle" size="xs" class="tabular-nums">
              已绑定 {{ scheme.boundProjectCount }} 个项目
            </UBadge>
            <UBadge color="neutral" variant="soft" size="xs" class="tabular-nums">
              {{ totalRuleCount }} 条规则
            </UBadge>
          </div>

          <p v-if="readonlyMode" class="text-xs text-muted break-words">
            {{ scheme.description || '无补充说明' }}
          </p>
          <UInput
            v-else
            v-model="descDraft"
            size="sm"
            placeholder="说明适用项目场景（可选）"
            class="w-full sm:max-w-lg"
          />
        </div>

        <div class="flex shrink-0 flex-wrap items-center gap-1.5">
          <UButton
            v-if="canManage && !scheme.isDefaultForWorkspace"
            size="xs"
            color="neutral"
            variant="outline"
            label="设为工作区默认"
            @click="emit('setDefault', scheme)"
          />
          <UButton
            v-if="canManage"
            size="xs"
            color="neutral"
            variant="soft"
            icon="i-lucide-copy"
            label="复制为自定义方案"
            @click="emit('clone', scheme)"
          />
          <UButton
            v-if="!readonlyMode"
            size="xs"
            color="primary"
            icon="i-lucide-save"
            label="保存变更"
            :loading="saving"
            @click="handleSave"
          />
          <template v-if="!readonlyMode">
            <template v-if="confirmDelete">
              <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="confirmDelete = false" />
              <UButton
                size="xs"
                color="error"
                variant="solid"
                label="确认删除"
                :loading="deleting"
                @click="handleDelete"
              />
            </template>
            <UButton
              v-else
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-trash-2"
              label="删除"
              class="hover:text-error"
              :disabled="scheme.boundProjectCount > 0"
              @click="confirmDelete = true"
            />
          </template>
        </div>
      </div>

      <UAlert
        v-if="scheme.isSystem"
        color="neutral"
        variant="subtle"
        icon="i-lucide-lock"
        title="系统预设方案为只读基准；如需微调规则，请点击「复制为自定义方案」。"
      />
      <p class="text-xs text-muted">
        同层优先级：用户组拒绝 &gt; 用户组允许 &gt; 任务身份拒绝 &gt; 任务身份允许 &gt; 项目角色拒绝 &gt; 项目角色允许 &gt; 默认拒绝；项目内的个人特例可覆盖本方案结果。
      </p>
    </div>

    <!-- 视图切换 -->
    <div class="flex flex-wrap items-center justify-between gap-2">
      <div class="inline-flex items-center rounded-md bg-elevated/60 p-0.5">
        <button
          type="button"
          class="rounded px-3 py-1 text-xs transition-colors"
          :class="viewMode === 'subject' ? 'bg-default text-default font-medium shadow-xs' : 'text-muted hover:text-default'"
          @click="viewMode = 'subject'"
        >
          按主体配置
        </button>
        <button
          type="button"
          class="rounded px-3 py-1 text-xs transition-colors"
          :class="viewMode === 'overview' ? 'bg-default text-default font-medium shadow-xs' : 'text-muted hover:text-default'"
          @click="viewMode = 'overview'"
        >
          角色能力总览
        </button>
      </div>
    </div>

    <!-- 主体优先配置视图 -->
    <div v-if="viewMode === 'subject'" class="space-y-4">
      <div class="space-y-2.5 border-b border-default/60 pb-3.5">
        <div class="flex flex-wrap items-center gap-1.5">
          <span class="mr-1 text-xs font-medium text-muted">项目角色</span>
          <UButton
            v-for="t in projectRoleTargets"
            :key="t.id"
            size="xs"
            :color="selectedSubjectId === t.id ? 'primary' : 'neutral'"
            :variant="selectedSubjectId === t.id ? 'soft' : 'ghost'"
            @click="selectedSubjectId = t.id"
          >
            <span>{{ t.label }}</span>
            <UBadge v-if="countRulesForSubject(t.id) > 0" color="neutral" variant="subtle" size="xs" class="ml-1 tabular-nums">
              {{ countRulesForSubject(t.id) }}
            </UBadge>
          </UButton>
        </div>

        <div class="flex flex-wrap items-center gap-1.5">
          <span class="mr-1 text-xs font-medium text-muted">任务参与身份</span>
          <UButton
            v-for="t in taskActorTargets"
            :key="t.id"
            size="xs"
            :color="selectedSubjectId === t.id ? 'primary' : 'neutral'"
            :variant="selectedSubjectId === t.id ? 'soft' : 'ghost'"
            @click="selectedSubjectId = t.id"
          >
            <span>{{ t.label }}</span>
            <UBadge v-if="countRulesForSubject(t.id) > 0" color="neutral" variant="subtle" size="xs" class="ml-1 tabular-nums">
              {{ countRulesForSubject(t.id) }}
            </UBadge>
          </UButton>
        </div>

        <div class="flex flex-wrap items-center gap-1.5">
          <span class="mr-1 text-xs font-medium text-muted">工作区用户组</span>
          <span v-if="groupTargets.length === 0" class="text-xs text-muted">
            暂无用户组，可在「成员与角色」中创建
          </span>
          <UButton
            v-for="t in groupTargets"
            :key="t.id"
            size="xs"
            :color="selectedSubjectId === t.id ? 'primary' : 'neutral'"
            :variant="selectedSubjectId === t.id ? 'soft' : 'ghost'"
            @click="selectedSubjectId = t.id"
          >
            <span>{{ t.label }}</span>
            <UBadge v-if="countRulesForSubject(t.id) > 0" color="neutral" variant="subtle" size="xs" class="ml-1 tabular-nums">
              {{ countRulesForSubject(t.id) }}
            </UBadge>
          </UButton>
        </div>
      </div>

      <PermissionRuleList
        :definitions="definitions"
        :model-value="currentSubjectEffects"
        :readonly="readonlyMode"
        @update:model-value="updateCurrentSubjectEffects"
      />
    </div>

    <!-- 只读角色能力总览（固定 3 角色 + 特例摘要列） -->
    <div v-else class="space-y-4">
      <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
        <UInput
          v-model="overviewSearch"
          icon="i-lucide-search"
          placeholder="搜索权限名称或键名"
          size="sm"
          class="min-w-0 flex-1"
        />
        <div class="flex flex-wrap items-center gap-1.5 shrink-0">
          <UButton
            size="xs"
            :color="overviewOnlyHighRisk ? 'warning' : 'neutral'"
            :variant="overviewOnlyHighRisk ? 'soft' : 'ghost'"
            label="仅看高危"
            @click="overviewOnlyHighRisk = !overviewOnlyHighRisk"
          />
          <UButton
            size="xs"
            :color="overviewCategory === '__ALL__' ? 'primary' : 'neutral'"
            :variant="overviewCategory === '__ALL__' ? 'soft' : 'ghost'"
            label="全部"
            @click="overviewCategory = '__ALL__'"
          />
          <UButton
            v-for="cat in overviewCategories"
            :key="cat.key"
            size="xs"
            :color="overviewCategory === cat.key ? 'primary' : 'neutral'"
            :variant="overviewCategory === cat.key ? 'soft' : 'ghost'"
            :label="cat.label"
            @click="overviewCategory = cat.key"
          />
        </div>
      </div>

      <div class="overflow-x-auto">
        <table class="w-full min-w-[600px] border-collapse text-xs">
          <thead>
            <tr class="border-b border-default text-left text-muted">
              <th class="py-2 pr-3 font-medium">权限项</th>
              <th class="w-24 py-2 px-2 text-center font-medium">Viewer</th>
              <th class="w-24 py-2 px-2 text-center font-medium">Member</th>
              <th class="w-24 py-2 px-2 text-center font-medium">Admin</th>
              <th class="w-40 py-2 pl-2 text-right font-medium">特例摘要</th>
            </tr>
          </thead>
          <tbody>
            <template v-for="group in overviewGrouped" :key="group.key">
              <tr class="border-b border-default/60 bg-elevated/30">
                <td colspan="5" class="py-1.5 px-2 font-semibold text-default">
                  {{ group.label }}
                </td>
              </tr>
              <tr
                v-for="item in group.items"
                :key="item.key"
                class="border-b border-default/40"
              >
                <td class="py-2 pr-3">
                  <div class="flex flex-wrap items-center gap-1.5">
                    <span class="font-medium text-default">{{ item.label }}</span>
                    <UBadge v-if="item.riskLevel === 'High'" color="warning" variant="subtle" size="xs">高危</UBadge>
                  </div>
                  <div class="font-mono text-xs text-muted/80">{{ item.key }}</div>
                </td>
                <td
                  v-for="role in (['Viewer', 'Member', 'Admin'] as const)"
                  :key="role"
                  class="py-2 px-2 text-center"
                >
                  <UBadge v-if="getRoleEffect(role, item.key) === 'Allow'" color="success" variant="subtle" size="xs">允许</UBadge>
                  <UBadge v-else-if="getRoleEffect(role, item.key) === 'Deny'" color="error" variant="subtle" size="xs">拒绝</UBadge>
                  <span v-else class="text-muted">—</span>
                </td>
                <td class="py-2 pl-2 text-right text-muted">
                  {{ getSpecialSummary(item.key) }}
                </td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
