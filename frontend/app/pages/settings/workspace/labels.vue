<script setup lang="ts">
import { LABEL_COLOR_PRESETS, type TaskLabelItem } from '~/types/atlas'
import { partitionLabelsByScope } from '~/utils/taskLabels'
import { canManageWorkspaceRole } from '~/utils/workspacePermissions'

useHead({
  title: '标签管理 · 工作区设置 · Noa.Atlas'
})

const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const canManage = computed(() => canManageWorkspaceRole(activeWorkspace.value?.myRole))

const labels = ref<TaskLabelItem[]>([])
const loading = ref(false)
const loadError = ref<string | null>(null)
const submitting = ref(false)
const deletingId = ref<string | null>(null)
const pendingDeleteId = ref<string | null>(null)

const modalOpen = ref(false)
const editingLabel = ref<TaskLabelItem | null>(null)
const form = reactive({
  name: '',
  color: '#6366f1',
  description: '',
  groupKey: '',
  groupName: '',
  sortOrder: 50
})

async function loadLabels() {
  loading.value = true
  loadError.value = null
  try {
    const all = await api.listLabels()
    labels.value = partitionLabelsByScope(all).workspaceLabels
  } catch (err) {
    loadError.value = err instanceof Error ? err.message : '加载工作区标签失败'
  } finally {
    loading.value = false
  }
}

watch(
  () => activeWorkspace.value?.id,
  (wsId) => {
    if (wsId) {
      void loadLabels()
    }
  },
  { immediate: true }
)

function openCreateModal() {
  editingLabel.value = null
  form.name = ''
  form.color = '#6366f1'
  form.description = ''
  form.groupKey = ''
  form.groupName = ''
  form.sortOrder = 50
  modalOpen.value = true
}

function openEditModal(item: TaskLabelItem) {
  editingLabel.value = item
  form.name = item.name
  form.color = item.color || '#64748b'
  form.description = item.description ?? ''
  form.groupKey = item.groupKey ?? ''
  form.groupName = item.groupName ?? ''
  form.sortOrder = item.sortOrder
  modalOpen.value = true
}

async function handleSave() {
  const name = form.name.trim()
  if (!name || submitting.value) return
  submitting.value = true
  try {
    const groupKey = form.groupKey.trim() || null
    const groupName = form.groupName.trim() || null
    const description = form.description.trim() || null
    const color = form.color.trim() || '#64748b'

    if (editingLabel.value) {
      await api.updateLabel(editingLabel.value.id, {
        name,
        color,
        description,
        clearDescription: !description,
        groupKey,
        groupName,
        clearGroup: !groupKey,
        sortOrder: Number(form.sortOrder) || 50
      })
      toast.add({ title: `已更新标签「${name}」`, color: 'success' })
    } else {
      await api.createLabel({
        projectId: null,
        name,
        color,
        description,
        groupKey,
        groupName,
        sortOrder: Number(form.sortOrder) || 50
      })
      toast.add({ title: `已创建工作区标签「${name}」`, color: 'success' })
    }
    modalOpen.value = false
    await loadLabels()
  } catch (err) {
    toast.add({
      title: editingLabel.value ? '更新标签失败' : '创建标签失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    submitting.value = false
  }
}

async function handleDelete(item: TaskLabelItem) {
  if (deletingId.value) return
  deletingId.value = item.id
  try {
    await api.deleteLabel(item.id)
    pendingDeleteId.value = null
    toast.add({ title: `已删除标签「${item.name}」`, color: 'neutral' })
    await loadLabels()
  } catch (err) {
    toast.add({
      title: '删除标签失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    deletingId.value = null
  }
}
</script>

<template>
  <WorkspaceSettingsShell title="标签管理">
    <template #actions>
      <UButton
        v-if="canManage"
        size="xs"
        color="primary"
        icon="i-lucide-plus"
        label="新建工作区标签"
        @click="openCreateModal"
      />
    </template>

    <div class="space-y-4">
      <div class="rounded-lg border border-default bg-default p-4 space-y-3">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <div>
            <h2 class="text-sm font-semibold text-default">工作区共享标签</h2>
            <p class="text-xs text-muted mt-0.5">
              工作区标签对下属所有项目默认可用；填写相同的互斥组标识（如 <code class="font-mono">type</code>）后，同组标签在同一任务上自动互斥单选。
            </p>
          </div>
          <UBadge color="neutral" variant="soft" size="sm" class="tabular-nums">
            共 {{ labels.length }} 个
          </UBadge>
        </div>

        <UAlert
          v-if="!canManage"
          color="neutral"
          variant="subtle"
          icon="i-lucide-lock"
          title="仅工作区所有者或管理员可编辑工作区共享标签。"
        />

        <UAlert
          v-if="loadError"
          color="error"
          variant="subtle"
          icon="i-lucide-alert-circle"
          :title="loadError"
        />

        <div v-if="loading && labels.length === 0" class="space-y-2">
          <USkeleton v-for="n in 4" :key="n" class="h-11 w-full rounded-lg" />
        </div>

        <div v-else-if="labels.length === 0" class="py-10 text-center text-xs text-muted">
          当前工作区暂无共享标签。
        </div>

        <div v-else class="divide-y divide-default rounded-lg border border-default overflow-hidden">
          <div
            v-for="item in labels"
            :key="item.id"
            class="flex flex-wrap items-center justify-between gap-3 px-3.5 py-2.5 hover:bg-elevated/40 transition-colors"
          >
            <div class="flex min-w-0 flex-1 flex-wrap items-center gap-2">
              <TaskLabelBadge :label="item" size="sm" />
              <UBadge
                v-if="item.groupKey"
                color="primary"
                variant="subtle"
                size="xs"
                class="font-mono"
              >
                互斥组: {{ item.groupName || item.groupKey }} ({{ item.groupKey }})
              </UBadge>
              <span v-if="item.description" class="truncate text-xs text-muted">
                {{ item.description }}
              </span>
            </div>

            <div v-if="canManage" class="flex shrink-0 items-center gap-1">
              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-pencil"
                aria-label="编辑标签"
                @click="openEditModal(item)"
              />

              <template v-if="pendingDeleteId === item.id">
                <UButton
                  size="xs"
                  color="error"
                  variant="soft"
                  label="确认删除"
                  :loading="deletingId === item.id"
                  @click="handleDelete(item)"
                />
                <UButton
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  label="取消"
                  @click="pendingDeleteId = null"
                />
              </template>
              <UButton
                v-else
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-trash-2"
                aria-label="删除标签"
                @click="pendingDeleteId = item.id"
              />
            </div>
          </div>
        </div>
      </div>
    </div>

    <UModal
      v-model:open="modalOpen"
      :title="editingLabel ? '编辑工作区标签' : '新建工作区标签'"
      :ui="{ content: 'sm:max-w-md' }"
    >
      <template #body>
        <form class="space-y-3.5" @submit.prevent="handleSave">
          <UFormField label="标签名称" required>
            <UInput v-model="form.name" size="sm" placeholder="例如：Bug、Epic、needs-info" class="w-full" />
          </UFormField>

          <UFormField label="颜色">
            <div class="space-y-2">
              <div class="flex flex-wrap items-center gap-1.5">
                <button
                  v-for="preset in LABEL_COLOR_PRESETS"
                  :key="preset"
                  type="button"
                  class="size-6 rounded-lg border-2 transition-transform"
                  :class="form.color.toLowerCase() === preset ? 'border-default scale-110' : 'border-transparent'"
                  :style="{ backgroundColor: preset }"
                  :aria-label="`选择颜色 ${preset}`"
                  @click="form.color = preset"
                />
              </div>
              <UInput v-model="form.color" size="sm" placeholder="#6366f1" class="w-36 font-mono" />
            </div>
          </UFormField>

          <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <UFormField label="互斥组标识（可选）" hint="同组内单选互斥">
              <UInput v-model="form.groupKey" size="sm" placeholder="如 type" class="w-full font-mono" />
            </UFormField>
            <UFormField label="互斥组显示名（可选）">
              <UInput v-model="form.groupName" size="sm" placeholder="如 类型" class="w-full" />
            </UFormField>
          </div>

          <UFormField label="描述（可选）">
            <UInput v-model="form.description" size="sm" placeholder="简短说明该标签的使用场景" class="w-full" />
          </UFormField>

          <div class="flex justify-end gap-2 pt-2">
            <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="modalOpen = false" />
            <UButton type="submit" size="sm" color="primary" :loading="submitting" :disabled="!form.name.trim()" :label="editingLabel ? '保存修改' : '创建标签'" />
          </div>
        </form>
      </template>
    </UModal>
  </WorkspaceSettingsShell>
</template>
