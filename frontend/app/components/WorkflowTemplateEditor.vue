<script setup lang="ts">
import {
  CATEGORY_META,
  LABEL_COLOR_PRESETS,
  type StateCategory,
  type WorkflowItem,
  type WorkflowStateInput,
  type WorkflowStateInUseItem,
  type WorkflowTransitionInput
} from '~/types/atlas'
import { AtlasApiError } from '~/utils/authClient'

interface EditableState {
  localKey: string
  id: string | null
  name: string
  category: StateCategory
  color: string
  isDefault: boolean
}

const props = defineProps<{
  workflow: WorkflowItem
  canManage: boolean
}>()

const emit = defineEmits<{
  saved: [updated: WorkflowItem]
  clone: [workflow: WorkflowItem]
  setDefault: [workflow: WorkflowItem]
  deleted: [workflowId: string]
}>()

const api = useAtlasApi()
const toast = useToast()

const readonlyMode = computed(() => props.workflow.isSystem || !props.canManage)

const nameDraft = ref('')
const descDraft = ref('')
const strictDraft = ref(false)
const statesDraft = ref<EditableState[]>([])
const transitionSet = ref<Set<string>>(new Set())

const saving = ref(false)
const deleting = ref(false)
const confirmDelete = ref(false)
const inUseConflictStates = ref<WorkflowStateInUseItem[]>([])
const removedStateMappings = reactive<Record<string, string>>({})

let tempSeq = 0

function edgeKey(fromKey: string, toKey: string): string {
  return `${fromKey}::${toKey}`
}

function hydrateFromWorkflow(wf: WorkflowItem) {
  nameDraft.value = wf.name
  descDraft.value = wf.description ?? ''
  strictDraft.value = wf.strictTransitions
  statesDraft.value = wf.states
    .slice()
    .sort((a, b) => a.sortOrder - b.sortOrder)
    .map(s => ({
      localKey: s.id,
      id: s.id,
      name: s.name,
      category: s.category,
      color: s.color || '#64748b',
      isDefault: s.isDefault
    }))
  const nextEdges = new Set<string>()
  for (const t of wf.transitions ?? []) {
    nextEdges.add(edgeKey(t.fromStateId, t.toStateId))
  }
  transitionSet.value = nextEdges
  confirmDelete.value = false
  inUseConflictStates.value = []
  Object.keys(removedStateMappings).forEach(k => delete removedStateMappings[k])
}

watch(() => props.workflow, hydrateFromWorkflow, { immediate: true })

const categoryItems: Array<{ label: string; value: StateCategory }> = [
  { label: CATEGORY_META.Open.label, value: 'Open' },
  { label: CATEGORY_META.Active.label, value: 'Active' },
  { label: CATEGORY_META.Closed.label, value: 'Closed' }
]

const previewStates = computed(() =>
  statesDraft.value.map(s => ({
    key: s.localKey,
    name: s.name.trim() || '未命名',
    category: s.category,
    color: s.color,
    isDefault: s.isDefault
  }))
)

const previewTransitions = computed(() => {
  const result: Array<{ fromKey: string; toKey: string }> = []
  for (const key of transitionSet.value) {
    const [fromKey, toKey] = key.split('::')
    if (fromKey && toKey) result.push({ fromKey, toKey })
  }
  return result
})

function hasEdge(fromKey: string, toKey: string): boolean {
  return transitionSet.value.has(edgeKey(fromKey, toKey))
}

function toggleEdge(fromKey: string, toKey: string) {
  if (readonlyMode.value || fromKey === toKey) return
  const k = edgeKey(fromKey, toKey)
  const next = new Set(transitionSet.value)
  if (next.has(k)) {
    next.delete(k)
  } else {
    next.add(k)
  }
  transitionSet.value = next
}

function addState() {
  if (readonlyMode.value) return
  tempSeq += 1
  const localKey = `tmp-${tempSeq}`
  statesDraft.value.push({
    localKey,
    id: null,
    name: `新状态 ${statesDraft.value.length + 1}`,
    category: 'Active',
    color: LABEL_COLOR_PRESETS[statesDraft.value.length % LABEL_COLOR_PRESETS.length] ?? '#64748b',
    isDefault: statesDraft.value.length === 0
  })
}

function removeState(idx: number) {
  if (readonlyMode.value || statesDraft.value.length <= 1) return
  const [removed] = statesDraft.value.splice(idx, 1)
  if (!removed) return
  if (removed.isDefault && statesDraft.value[0]) {
    statesDraft.value[0].isDefault = true
  }
  const next = new Set<string>()
  for (const key of transitionSet.value) {
    const [f, t] = key.split('::')
    if (f !== removed.localKey && t !== removed.localKey) {
      next.add(key)
    }
  }
  transitionSet.value = next
}

function moveState(idx: number, delta: -1 | 1) {
  if (readonlyMode.value) return
  const target = idx + delta
  if (target < 0 || target >= statesDraft.value.length) return
  const list = statesDraft.value.slice()
  const [item] = list.splice(idx, 1)
  if (!item) return
  list.splice(target, 0, item)
  statesDraft.value = list
}

function setDefaultState(localKey: string) {
  if (readonlyMode.value) return
  for (const s of statesDraft.value) {
    s.isDefault = s.localKey === localKey
  }
}

const remainingPersistedStateOptions = computed(() =>
  statesDraft.value
    .filter(s => Boolean(s.id))
    .map(s => ({ label: s.name.trim() || '未命名', value: s.id! }))
)

function buildPayload(withMappings = false) {
  const states: WorkflowStateInput[] = statesDraft.value.map((s, idx) => ({
    id: s.id,
    name: s.name.trim(),
    category: s.category,
    color: s.color.trim() || '#64748b',
    sortOrder: (idx + 1) * 10,
    isDefault: s.isDefault,
    tempKey: s.id ? null : s.localKey
  }))

  const keyToState = new Map(statesDraft.value.map(s => [s.localKey, s]))
  const transitions: WorkflowTransitionInput[] = []
  for (const key of transitionSet.value) {
    const [fromKey, toKey] = key.split('::')
    if (!fromKey || !toKey || fromKey === toKey) continue
    const fromState = keyToState.get(fromKey)
    const toState = keyToState.get(toKey)
    if (!fromState || !toState) continue
    transitions.push({
      fromStateId: fromState.id,
      toStateId: toState.id,
      fromTempKey: fromState.id ? null : fromState.localKey,
      toTempKey: toState.id ? null : toState.localKey,
      name: null
    })
  }

  return {
    name: nameDraft.value.trim(),
    description: descDraft.value.trim() || null,
    clearDescription: !descDraft.value.trim(),
    strictTransitions: strictDraft.value,
    states,
    transitions,
    removedStateMappings: withMappings ? { ...removedStateMappings } : null
  }
}

async function handleSave(withMappings = false) {
  if (readonlyMode.value || saving.value) return
  if (!nameDraft.value.trim()) {
    toast.add({ title: '请填写工作流名称', color: 'warning' })
    return
  }
  if (statesDraft.value.some(s => !s.name.trim())) {
    toast.add({ title: '所有状态必须填写名称', color: 'warning' })
    return
  }

  saving.value = true
  try {
    const updated = await api.updateWorkflow(props.workflow.id, buildPayload(withMappings))
    inUseConflictStates.value = []
    Object.keys(removedStateMappings).forEach(k => delete removedStateMappings[k])
    toast.add({ title: `已保存工作流「${updated.name}」`, color: 'success' })
    emit('saved', updated)
  } catch (err) {
    if (err instanceof AtlasApiError && err.status === 409 && err.body && typeof err.body === 'object') {
      const body = err.body as { code?: string; affectedStates?: WorkflowStateInUseItem[] }
      if (body.code === 'workflow_state_in_use' && Array.isArray(body.affectedStates)) {
        inUseConflictStates.value = body.affectedStates
        const fallbackId = remainingPersistedStateOptions.value[0]?.value ?? ''
        for (const item of body.affectedStates) {
          if (!removedStateMappings[item.stateId]) {
            removedStateMappings[item.stateId] = fallbackId
          }
        }
        toast.add({
          title: '被删除的状态下仍有任务',
          description: '请在下方为受影响任务指定迁移目标状态后再次确认保存。',
          color: 'warning'
        })
        return
      }
    }
    toast.add({
      title: '保存工作流失败',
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
    await api.deleteWorkflow(props.workflow.id)
    toast.add({ title: `已删除工作流「${props.workflow.name}」`, color: 'neutral' })
    emit('deleted', props.workflow.id)
  } catch (err) {
    toast.add({
      title: '无法删除工作流',
      description: err instanceof Error ? err.message : '请确认无项目引用该工作流',
      color: 'error'
    })
  } finally {
    deleting.value = false
    confirmDelete.value = false
  }
}
</script>

<template>
  <div class="space-y-4">
    <!-- 顶部标题与操作 -->
    <div class="flex flex-wrap items-start justify-between gap-3">
      <div class="space-y-1 min-w-0">
        <div class="flex flex-wrap items-center gap-2">
          <h2 class="text-sm font-semibold text-default truncate">{{ workflow.name }}</h2>
          <UBadge v-if="workflow.isSystem" color="neutral" variant="soft" size="xs">系统只读</UBadge>
          <UBadge v-else color="primary" variant="subtle" size="xs">工作区自定义</UBadge>
          <UBadge v-if="workflow.isWorkspaceDefault" color="success" variant="subtle" size="xs">工作区默认</UBadge>
          <span class="text-xs text-muted tabular-nums">{{ workflow.usageCount }} 个项目使用</span>
        </div>
        <p v-if="workflow.description && readonlyMode" class="text-xs text-muted">
          {{ workflow.description }}
        </p>
      </div>

      <div class="flex flex-wrap items-center gap-1.5 shrink-0">
        <UButton
          v-if="canManage && !workflow.isWorkspaceDefault"
          size="xs"
          color="neutral"
          variant="outline"
          icon="i-lucide-star"
          label="设为默认"
          @click="emit('setDefault', workflow)"
        />
        <UButton
          v-if="canManage"
          size="xs"
          color="neutral"
          variant="soft"
          icon="i-lucide-copy"
          :label="workflow.isSystem ? '复制为工作区模板' : '复制模板'"
          @click="emit('clone', workflow)"
        />
        <template v-if="!readonlyMode">
          <template v-if="confirmDelete">
            <UButton size="xs" color="error" variant="soft" label="确认删除" :loading="deleting" @click="handleDelete" />
            <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="confirmDelete = false" />
          </template>
          <UButton
            v-else
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-trash-2"
            :disabled="workflow.usageCount > 0 || workflow.isWorkspaceDefault"
            :title="workflow.usageCount > 0 ? '仍有项目引用，不可删除' : '删除模板'"
            aria-label="删除工作流模板"
            @click="confirmDelete = true"
          />
        </template>
      </div>
    </div>

    <!-- 实时迷你状态流预览 -->
    <WorkflowFlowPreview
      :states="previewStates"
      :transitions="previewTransitions"
      :strict-transitions="strictDraft"
    />

    <!-- 基础信息与严格模式开关 -->
    <div v-if="!readonlyMode" class="rounded-lg border border-default bg-default p-4 space-y-3">
      <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
        <UFormField label="模板名称" required>
          <UInput v-model="nameDraft" size="sm" class="w-full" />
        </UFormField>
        <UFormField label="说明">
          <UInput v-model="descDraft" size="sm" placeholder="适用场景说明" class="w-full" />
        </UFormField>
      </div>

      <div class="flex items-center justify-between gap-3 rounded-lg border border-default/70 bg-elevated/30 px-3 py-2">
        <div>
          <div class="text-xs font-medium text-default">严格流转模式（StrictTransitions）</div>
          <p class="text-xs text-muted">
            开启后，任务状态变更与看板拖拽只能按下方流转矩阵中勾选的路径推进，非法跳转将被阻止。
          </p>
        </div>
        <USwitch v-model="strictDraft" size="sm" />
      </div>
    </div>

    <!-- 状态清单 -->
    <div class="rounded-lg border border-default bg-default p-4 space-y-3">
      <div class="flex items-center justify-between gap-2">
        <h3 class="text-xs font-semibold text-default">状态清单（{{ statesDraft.length }}）</h3>
        <UButton
          v-if="!readonlyMode"
          size="xs"
          color="neutral"
          variant="soft"
          icon="i-lucide-plus"
          label="新增状态"
          @click="addState"
        />
      </div>

      <div class="space-y-2">
        <div
          v-for="(st, idx) in statesDraft"
          :key="st.localKey"
          class="flex flex-wrap items-center gap-2 rounded-lg border border-default/80 bg-elevated/20 px-2.5 py-2"
        >
          <span class="size-3 shrink-0 rounded-full" :style="{ backgroundColor: st.color }" />

          <template v-if="readonlyMode">
            <span class="text-xs font-medium text-default">{{ st.name }}</span>
            <UBadge color="neutral" variant="subtle" size="xs">{{ CATEGORY_META[st.category].label }}</UBadge>
            <UBadge v-if="st.isDefault" color="primary" variant="subtle" size="xs">初始默认</UBadge>
          </template>

          <template v-else>
            <UInput v-model="st.name" size="xs" placeholder="状态名" class="w-32" />
            <USelect v-model="st.category" :items="categoryItems" size="xs" class="w-24" />
            <UInput v-model="st.color" size="xs" class="w-24 font-mono" />
            <UButton
              size="xs"
              :color="st.isDefault ? 'primary' : 'neutral'"
              :variant="st.isDefault ? 'soft' : 'ghost'"
              label="默认"
              @click="setDefaultState(st.localKey)"
            />
            <div class="ml-auto flex items-center gap-0.5">
              <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-arrow-up" :disabled="idx === 0" aria-label="上移" @click="moveState(idx, -1)" />
              <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-arrow-down" :disabled="idx === statesDraft.length - 1" aria-label="下移" @click="moveState(idx, 1)" />
              <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-x" :disabled="statesDraft.length <= 1" aria-label="移除状态" @click="removeState(idx)" />
            </div>
          </template>
        </div>
      </div>
    </div>

    <!-- 可视化流转矩阵（严格模式） -->
    <div v-if="strictDraft" class="rounded-lg border border-default bg-default p-4 space-y-3">
      <div>
        <h3 class="text-xs font-semibold text-default">可视化流转矩阵</h3>
        <p class="text-xs text-muted mt-0.5">勾选行（源状态）允许流向的列（目标状态）。</p>
      </div>

      <div class="overflow-x-auto">
        <table class="w-full border-collapse text-xs">
          <thead>
            <tr class="border-b border-default text-muted">
              <th class="py-1.5 pr-3 text-left font-medium">从 \ 到</th>
              <th
                v-for="col in statesDraft"
                :key="col.localKey"
                class="px-2 py-1.5 text-center font-medium whitespace-nowrap"
              >
                <span class="inline-flex items-center gap-1">
                  <span class="size-2 rounded-full" :style="{ backgroundColor: col.color }" />
                  {{ col.name || '未命名' }}
                </span>
              </th>
            </tr>
          </thead>
          <tbody class="divide-y divide-default/60">
            <tr v-for="row in statesDraft" :key="row.localKey">
              <td class="py-2 pr-3 font-medium text-default whitespace-nowrap">
                <span class="inline-flex items-center gap-1.5">
                  <span class="size-2 rounded-full" :style="{ backgroundColor: row.color }" />
                  {{ row.name || '未命名' }}
                </span>
              </td>
              <td
                v-for="col in statesDraft"
                :key="col.localKey"
                class="px-2 py-2 text-center"
              >
                <span v-if="row.localKey === col.localKey" class="text-muted/40">—</span>
                <button
                  v-else
                  type="button"
                  :disabled="readonlyMode"
                  class="inline-flex size-6 items-center justify-center rounded-lg border transition-colors"
                  :class="hasEdge(row.localKey, col.localKey)
                    ? 'border-primary bg-primary/15 text-primary'
                    : 'border-default bg-transparent text-transparent hover:border-primary/50'"
                  :aria-label="`${row.name} 流转至 ${col.name}`"
                  @click="toggleEdge(row.localKey, col.localKey)"
                >
                  <UIcon name="i-lucide-check" class="size-3.5" />
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 409 删除被占用状态迁移映射提示区 -->
    <div
      v-if="inUseConflictStates.length > 0"
      class="rounded-lg border border-warning/40 bg-warning/8 p-4 space-y-3"
    >
      <div class="text-xs font-semibold text-default">
        被移除的状态下仍有活跃任务，请选择迁移目标状态后重新保存：
      </div>
      <div class="space-y-2">
        <div
          v-for="item in inUseConflictStates"
          :key="item.stateId"
          class="flex flex-wrap items-center justify-between gap-2 text-xs"
        >
          <span>
            <strong class="text-default">{{ item.stateName }}</strong>
            <span class="text-muted ml-1">({{ item.taskCount }} 个任务)</span>
          </span>
          <USelect
            v-model="removedStateMappings[item.stateId]"
            :items="remainingPersistedStateOptions"
            size="xs"
            class="w-44"
          />
        </div>
      </div>
      <div class="flex justify-end gap-2">
        <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="inUseConflictStates = []" />
        <UButton size="xs" color="primary" :loading="saving" label="确认迁移并保存" @click="handleSave(true)" />
      </div>
    </div>

    <!-- 底部保存条 -->
    <div v-if="!readonlyMode" class="flex justify-end gap-2">
      <UButton size="sm" color="neutral" variant="ghost" label="重置更改" @click="hydrateFromWorkflow(workflow)" />
      <UButton size="sm" color="primary" :loading="saving" label="保存模板" @click="handleSave(false)" />
    </div>
  </div>
</template>
