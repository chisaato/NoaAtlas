<script setup lang="ts">
import type { WorkflowItem } from '~/types/atlas'
import { canManageWorkspaceRole } from '~/utils/workspacePermissions'

useHead({
  title: '工作流模板 · 工作区设置 · Noa.Atlas'
})

const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const canManage = computed(() => canManageWorkspaceRole(activeWorkspace.value?.myRole))

const workflows = ref<WorkflowItem[]>([])
const loading = ref(false)
const loadError = ref<string | null>(null)
const selectedId = ref<string | null>(null)

const createModalOpen = ref(false)
const createSubmitting = ref(false)
const createForm = reactive({
  name: '',
  description: '',
  strictTransitions: false
})

const selectedWorkflow = computed(() =>
  workflows.value.find(w => w.id === selectedId.value) ?? workflows.value[0] ?? null
)

const systemWorkflows = computed(() => workflows.value.filter(w => w.isSystem))
const customWorkflows = computed(() => workflows.value.filter(w => !w.isSystem))

async function loadWorkflows(selectTargetId?: string) {
  loading.value = true
  loadError.value = null
  try {
    const list = await api.listWorkflows()
    workflows.value = list
    if (selectTargetId && list.some(w => w.id === selectTargetId)) {
      selectedId.value = selectTargetId
    } else if (!selectedId.value || !list.some(w => w.id === selectedId.value)) {
      selectedId.value = list[0]?.id ?? null
    }
  } catch (err) {
    loadError.value = err instanceof Error ? err.message : '加载工作流模板失败'
  } finally {
    loading.value = false
  }
}

watch(
  () => activeWorkspace.value?.id,
  (wsId) => {
    if (wsId) void loadWorkflows()
  },
  { immediate: true }
)

async function handleCreateWorkflow() {
  const name = createForm.name.trim()
  if (!name || createSubmitting.value) return
  createSubmitting.value = true
  try {
    const created = await api.createWorkflow({
      name,
      description: createForm.description.trim() || null,
      strictTransitions: createForm.strictTransitions,
      states: [
        { id: null, name: '待办', category: 'Open', color: '#64748b', sortOrder: 10, isDefault: true, tempKey: 's1' },
        { id: null, name: '进行中', category: 'Active', color: '#3b82f6', sortOrder: 20, isDefault: false, tempKey: 's2' },
        { id: null, name: '已完成', category: 'Closed', color: '#10b981', sortOrder: 30, isDefault: false, tempKey: 's3' }
      ],
      transitions: createForm.strictTransitions
        ? [
            { fromTempKey: 's1', toTempKey: 's2' },
            { fromTempKey: 's2', toTempKey: 's3' },
            { fromTempKey: 's2', toTempKey: 's1' }
          ]
        : []
    })
    createModalOpen.value = false
    createForm.name = ''
    createForm.description = ''
    createForm.strictTransitions = false
    toast.add({ title: `已创建工作流模板「${created.name}」`, color: 'success' })
    await loadWorkflows(created.id)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    toast.add({
      title: '创建工作流失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    createSubmitting.value = false
  }
}

async function handleClone(wf: WorkflowItem) {
  try {
    const cloned = await api.cloneWorkflow(wf.id, {
      name: `${wf.name} 副本`
    })
    toast.add({ title: `已复制为「${cloned.name}」`, color: 'success' })
    await loadWorkflows(cloned.id)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    toast.add({
      title: '复制工作流失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  }
}

async function handleSetDefault(wf: WorkflowItem) {
  try {
    await api.setDefaultWorkflow(wf.id)
    toast.add({ title: `已将「${wf.name}」设为工作区默认工作流`, color: 'success' })
    await loadWorkflows(wf.id)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    toast.add({
      title: '设置默认失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  }
}

async function handleSaved(updated: WorkflowItem) {
  await loadWorkflows(updated.id)
  await ws.refreshMetadata({ force: true })
}

async function handleDeleted() {
  selectedId.value = null
  await loadWorkflows()
  await ws.refreshMetadata({ force: true })
}
</script>

<template>
  <WorkspaceSettingsShell title="工作流模板">
    <template #actions>
      <UButton
        v-if="canManage"
        size="xs"
        color="primary"
        icon="i-lucide-plus"
        label="新建工作流"
        @click="createModalOpen = true"
      />
    </template>

    <div class="space-y-4">
      <UAlert
        v-if="!canManage"
        color="neutral"
        variant="subtle"
        icon="i-lucide-lock"
        title="仅工作区所有者或管理员可维护工作流模板库；各项目可在项目设置中套用这些模板。"
      />

      <UAlert
        v-if="loadError"
        color="error"
        variant="subtle"
        icon="i-lucide-alert-circle"
        :title="loadError"
      />

      <div class="grid grid-cols-1 gap-6 lg:grid-cols-[260px_minmax(0,1fr)] lg:gap-8 items-start">
        <!-- 左侧模板列表 -->
        <div class="space-y-3 lg:border-r lg:border-default/60 lg:pr-6">
          <div v-if="loading && workflows.length === 0" class="space-y-2">
            <USkeleton v-for="n in 4" :key="n" class="h-10 w-full rounded-lg" />
          </div>

          <template v-else>
            <div class="space-y-1">
              <div class="px-2 text-xs font-medium text-muted">系统内置模板（只读）</div>
              <button
                v-for="wf in systemWorkflows"
                :key="wf.id"
                type="button"
                class="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs transition-colors"
                :class="selectedWorkflow?.id === wf.id ? 'bg-primary/10 text-default font-medium' : 'text-default hover:bg-elevated/60'"
                @click="selectedId = wf.id"
              >
                <span class="truncate">{{ wf.name }}</span>
                <span class="flex shrink-0 items-center gap-1">
                  <UBadge v-if="wf.isWorkspaceDefault" color="success" variant="subtle" size="xs">默认</UBadge>
                  <UBadge v-if="wf.strictTransitions" color="warning" variant="subtle" size="xs">严格</UBadge>
                </span>
              </button>
            </div>

            <div class="border-t border-default/60 pt-2.5 space-y-1">
              <div class="px-2 text-xs font-medium text-muted">工作区自定义模板</div>
              <div v-if="customWorkflows.length === 0" class="px-2 py-2 text-xs text-muted">
                暂无自定义模板，可点击右上角新建或复制系统模板。
              </div>
              <button
                v-for="wf in customWorkflows"
                :key="wf.id"
                type="button"
                class="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs transition-colors"
                :class="selectedWorkflow?.id === wf.id ? 'bg-primary/10 text-default font-medium' : 'text-default hover:bg-elevated/60'"
                @click="selectedId = wf.id"
              >
                <span class="truncate">{{ wf.name }}</span>
                <span class="flex shrink-0 items-center gap-1">
                  <UBadge v-if="wf.isWorkspaceDefault" color="success" variant="subtle" size="xs">默认</UBadge>
                  <UBadge v-if="wf.strictTransitions" color="warning" variant="subtle" size="xs">严格</UBadge>
                </span>
              </button>
            </div>
          </template>
        </div>

        <!-- 右侧编辑器 -->
        <div class="min-w-0">
          <WorkflowTemplateEditor
            v-if="selectedWorkflow"
            :workflow="selectedWorkflow"
            :can-manage="canManage"
            @saved="handleSaved"
            @clone="handleClone"
            @set-default="handleSetDefault"
            @deleted="handleDeleted"
          />
        </div>
      </div>
    </div>

    <UModal v-model:open="createModalOpen" title="新建工作流模板" :ui="{ content: 'sm:max-w-md' }">
      <template #body>
        <form class="space-y-3.5" @submit.prevent="handleCreateWorkflow">
          <UFormField label="模板名称" required>
            <UInput v-model="createForm.name" size="sm" placeholder="例如：研发发布流" class="w-full" />
          </UFormField>
          <UFormField label="说明（可选）">
            <UInput v-model="createForm.description" size="sm" placeholder="简述适用项目类型" class="w-full" />
          </UFormField>
          <div class="flex items-center justify-between gap-2 rounded-lg border border-default/70 px-3 py-2">
            <span class="text-xs text-default">启用严格流转模式</span>
            <USwitch v-model="createForm.strictTransitions" size="sm" />
          </div>
          <div class="flex justify-end gap-2 pt-2">
            <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="createModalOpen = false" />
            <UButton type="submit" size="sm" color="primary" :loading="createSubmitting" :disabled="!createForm.name.trim()" label="创建模板" />
          </div>
        </form>
      </template>
    </UModal>
  </WorkspaceSettingsShell>
</template>
