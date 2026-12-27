<script setup lang="ts">
import { LABEL_COLOR_PRESETS, type LabelSetItem, type TaskLabelItem } from '~/types/atlas'
import { canManageWorkspaceRole } from '~/utils/workspacePermissions'

useHead({
  title: '标签集模板 · 工作区设置 · Noa.Atlas'
})

const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const canManage = computed(() => canManageWorkspaceRole(activeWorkspace.value?.myRole))

const labelSets = ref<LabelSetItem[]>([])
const selectedSetId = ref<string | null>(null)
const loading = ref(false)
const loadError = ref<string | null>(null)

// 标签集弹窗状态
const setModalOpen = ref(false)
const editingSet = ref<LabelSetItem | null>(null)
const setSubmitting = ref(false)
const pendingDeleteSetId = ref<string | null>(null)
const deletingSetId = ref<string | null>(null)
const setForm = reactive({ name: '', description: '' })

// 标签项弹窗状态
const labelModalOpen = ref(false)
const editingLabel = ref<TaskLabelItem | null>(null)
const labelSubmitting = ref(false)
const deletingLabelId = ref<string | null>(null)
const pendingDeleteLabelId = ref<string | null>(null)
const labelForm = reactive({
  name: '',
  color: '#6366f1',
  description: '',
  groupKey: '',
  groupName: '',
  sortOrder: 50
})

const selectedSet = computed(() =>
  labelSets.value.find(s => s.id === selectedSetId.value) ?? labelSets.value[0] ?? null
)

async function loadLabelSets(targetId?: string) {
  loading.value = true
  loadError.value = null
  try {
    const list = await api.listLabelSets()
    labelSets.value = list
    if (targetId && list.some(s => s.id === targetId)) {
      selectedSetId.value = targetId
    } else if (!selectedSetId.value || !list.some(s => s.id === selectedSetId.value)) {
      selectedSetId.value = list.find(s => s.isDefault)?.id ?? list[0]?.id ?? null
    }
  } catch (err) {
    loadError.value = err instanceof Error ? err.message : '加载标签集模板失败'
  } finally {
    loading.value = false
  }
}

watch(
  () => activeWorkspace.value?.id,
  (wsId) => {
    if (wsId) void loadLabelSets()
  },
  { immediate: true }
)

function openCreateSetModal() {
  editingSet.value = null
  setForm.name = ''
  setForm.description = ''
  setModalOpen.value = true
}

function openEditSetModal(item: LabelSetItem) {
  editingSet.value = item
  setForm.name = item.name
  setForm.description = item.description ?? ''
  setModalOpen.value = true
}

async function handleSaveSet() {
  const name = setForm.name.trim()
  if (!name || setSubmitting.value) return
  setSubmitting.value = true
  try {
    if (editingSet.value) {
      const updated = await api.updateLabelSet(editingSet.value.id, {
        name,
        description: setForm.description.trim() || null,
        clearDescription: !setForm.description.trim()
      })
      toast.add({ title: `已更新标签集「${updated.name}」`, color: 'success' })
      setModalOpen.value = false
      await loadLabelSets(updated.id)
    } else {
      const created = await api.createLabelSet({
        name,
        description: setForm.description.trim() || null
      })
      toast.add({ title: `已创建标签集模板「${created.name}」`, color: 'success' })
      setModalOpen.value = false
      await loadLabelSets(created.id)
    }
  } catch (err) {
    toast.add({
      title: editingSet.value ? '更新标签集失败' : '创建标签集失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    setSubmitting.value = false
  }
}

async function handleCloneSet(item: LabelSetItem) {
  try {
    const cloned = await api.cloneLabelSet(item.id, { name: `${item.name} 副本` })
    toast.add({ title: `已复制标签集「${cloned.name}」`, color: 'success' })
    await loadLabelSets(cloned.id)
  } catch (err) {
    toast.add({
      title: '复制标签集失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  }
}

async function handleSetDefaultLabelSet(item: LabelSetItem) {
  try {
    await api.setDefaultLabelSet(item.id)
    toast.add({ title: `已将「${item.name}」设为工作区默认标签集`, color: 'success' })
    await loadLabelSets(item.id)
  } catch (err) {
    toast.add({
      title: '设置默认失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  }
}

async function handleDeleteSet(item: LabelSetItem) {
  if (deletingSetId.value) return
  deletingSetId.value = item.id
  try {
    await api.deleteLabelSet(item.id)
    pendingDeleteSetId.value = null
    toast.add({ title: `已删除标签集「${item.name}」`, color: 'neutral' })
    selectedSetId.value = null
    await loadLabelSets()
  } catch (err) {
    toast.add({
      title: '无法删除标签集',
      description: err instanceof Error ? err.message : '默认或在用标签集不可删除',
      color: 'error'
    })
  } finally {
    deletingSetId.value = null
  }
}

function openCreateLabelModal() {
  editingLabel.value = null
  labelForm.name = ''
  labelForm.color = '#6366f1'
  labelForm.description = ''
  labelForm.groupKey = ''
  labelForm.groupName = ''
  labelForm.sortOrder = 50
  labelModalOpen.value = true
}

function openEditLabelModal(item: TaskLabelItem) {
  editingLabel.value = item
  labelForm.name = item.name
  labelForm.color = item.color || '#64748b'
  labelForm.description = item.description ?? ''
  labelForm.groupKey = item.groupKey ?? ''
  labelForm.groupName = item.groupName ?? ''
  labelForm.sortOrder = item.sortOrder
  labelModalOpen.value = true
}

async function handleSaveLabel() {
  const currentSet = selectedSet.value
  const name = labelForm.name.trim()
  if (!currentSet || !name || labelSubmitting.value) return
  labelSubmitting.value = true
  try {
    const groupKey = labelForm.groupKey.trim() || null
    const groupName = labelForm.groupName.trim() || null
    const description = labelForm.description.trim() || null
    const color = labelForm.color.trim() || '#64748b'

    if (editingLabel.value) {
      await api.updateLabel(editingLabel.value.id, {
        name,
        color,
        description,
        clearDescription: !description,
        groupKey,
        groupName,
        clearGroup: !groupKey,
        sortOrder: Number(labelForm.sortOrder) || 50
      })
      toast.add({ title: `已更新标签「${name}」`, color: 'success' })
    } else {
      await api.createLabel({
        labelSetId: currentSet.id,
        name,
        color,
        description,
        groupKey,
        groupName,
        sortOrder: Number(labelForm.sortOrder) || 50
      })
      toast.add({ title: `已添加标签「${name}」`, color: 'success' })
    }
    labelModalOpen.value = false
    await loadLabelSets(currentSet.id)
  } catch (err) {
    toast.add({
      title: editingLabel.value ? '更新标签失败' : '创建标签失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    labelSubmitting.value = false
  }
}

async function handleDeleteLabel(item: TaskLabelItem) {
  if (deletingLabelId.value || !selectedSet.value) return
  deletingLabelId.value = item.id
  try {
    await api.deleteLabel(item.id)
    pendingDeleteLabelId.value = null
    toast.add({ title: `已删除标签「${item.name}」`, color: 'neutral' })
    await loadLabelSets(selectedSet.value.id)
  } catch (err) {
    toast.add({
      title: '删除标签失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    deletingLabelId.value = null
  }
}
</script>

<template>
  <WorkspaceSettingsShell title="标签集模板">
    <template #actions>
      <UButton
        v-if="canManage"
        size="xs"
        color="primary"
        icon="i-lucide-plus"
        label="新建标签集"
        @click="openCreateSetModal"
      />
    </template>

    <div class="space-y-4">
      <UAlert
        v-if="!canManage"
        color="neutral"
        variant="subtle"
        icon="i-lucide-lock"
        title="仅工作区所有者或管理员可编辑标签集模板；各项目在项目设置中选择套用。"
      />

      <UAlert
        v-if="loadError"
        color="error"
        variant="subtle"
        icon="i-lucide-alert-circle"
        :title="loadError"
      />

      <div class="grid grid-cols-1 lg:grid-cols-12 gap-4 items-start">
        <!-- 左侧标签集列表 -->
        <div class="lg:col-span-4 rounded-lg border border-default bg-default p-3 space-y-1.5">
          <div class="px-2 text-xs font-medium text-muted">工作区标签集（{{ labelSets.length }}）</div>
          <div v-if="loading && labelSets.length === 0" class="space-y-2 pt-1">
            <USkeleton v-for="n in 3" :key="n" class="h-10 w-full rounded-lg" />
          </div>
          <button
            v-for="item in labelSets"
            v-else
            :key="item.id"
            type="button"
            class="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs transition-colors"
            :class="selectedSet?.id === item.id ? 'bg-primary/10 text-default font-medium' : 'text-default hover:bg-elevated/60'"
            @click="selectedSetId = item.id"
          >
            <span class="min-w-0 truncate">{{ item.name }}</span>
            <span class="flex shrink-0 items-center gap-1">
              <UBadge v-if="item.isDefault" color="success" variant="subtle" size="xs">默认</UBadge>
              <span class="font-mono text-muted tabular-nums">{{ item.labels.length }}</span>
            </span>
          </button>
        </div>

        <!-- 右侧当前标签集详情与标签管理 -->
        <div v-if="selectedSet" class="lg:col-span-8 rounded-lg border border-default bg-default p-4 space-y-4">
          <div class="flex flex-wrap items-start justify-between gap-3">
            <div class="space-y-0.5 min-w-0">
              <div class="flex flex-wrap items-center gap-2">
                <h2 class="text-sm font-semibold text-default truncate">{{ selectedSet.name }}</h2>
                <UBadge v-if="selectedSet.isDefault" color="success" variant="subtle" size="xs">工作区默认</UBadge>
                <span class="text-xs text-muted tabular-nums">{{ selectedSet.usageCount }} 个项目使用</span>
              </div>
              <p v-if="selectedSet.description" class="text-xs text-muted">{{ selectedSet.description }}</p>
            </div>

            <div v-if="canManage" class="flex flex-wrap items-center gap-1 shrink-0">
              <UButton
                v-if="!selectedSet.isDefault"
                size="xs"
                color="neutral"
                variant="outline"
                icon="i-lucide-star"
                label="设为默认"
                @click="handleSetDefaultLabelSet(selectedSet)"
              />
              <UButton size="xs" color="neutral" variant="soft" icon="i-lucide-copy" label="复制" @click="handleCloneSet(selectedSet)" />
              <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-pencil" aria-label="重命名标签集" @click="openEditSetModal(selectedSet)" />
              <template v-if="pendingDeleteSetId === selectedSet.id">
                <UButton size="xs" color="error" variant="soft" label="确认删除" :loading="deletingSetId === selectedSet.id" @click="handleDeleteSet(selectedSet)" />
                <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="pendingDeleteSetId = null" />
              </template>
              <UButton
                v-else
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-trash-2"
                :disabled="selectedSet.isDefault || selectedSet.usageCount > 0"
                :title="selectedSet.isDefault ? '默认标签集不可删除' : selectedSet.usageCount > 0 ? '仍有项目引用' : '删除标签集'"
                aria-label="删除标签集"
                @click="pendingDeleteSetId = selectedSet.id"
              />
            </div>
          </div>

          <div class="flex items-center justify-between border-t border-default/60 pt-3">
            <span class="text-xs font-medium text-muted">包含标签（{{ selectedSet.labels.length }}）</span>
            <UButton
              v-if="canManage"
              size="xs"
              color="primary"
              variant="soft"
              icon="i-lucide-plus"
              label="添加标签"
              @click="openCreateLabelModal"
            />
          </div>

          <div v-if="selectedSet.labels.length === 0" class="py-8 text-center text-xs text-muted">
            该标签集暂无标签。
          </div>

          <div v-else class="divide-y divide-default rounded-lg border border-default overflow-hidden">
            <div
              v-for="item in selectedSet.labels"
              :key="item.id"
              class="flex flex-wrap items-center justify-between gap-3 px-3.5 py-2.5 hover:bg-elevated/40 transition-colors"
            >
              <div class="flex min-w-0 flex-1 flex-wrap items-center gap-2">
                <TaskLabelBadge :label="item" size="sm" />
                <UBadge v-if="item.groupKey" color="primary" variant="subtle" size="xs" class="font-mono">
                  互斥组: {{ item.groupName || item.groupKey }} ({{ item.groupKey }})
                </UBadge>
                <span v-if="item.description" class="truncate text-xs text-muted">{{ item.description }}</span>
              </div>

              <div v-if="canManage" class="flex shrink-0 items-center gap-1">
                <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-pencil" aria-label="编辑标签" @click="openEditLabelModal(item)" />
                <template v-if="pendingDeleteLabelId === item.id">
                  <UButton size="xs" color="error" variant="soft" label="确认删除" :loading="deletingLabelId === item.id" @click="handleDeleteLabel(item)" />
                  <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="pendingDeleteLabelId = null" />
                </template>
                <UButton v-else size="xs" color="neutral" variant="ghost" icon="i-lucide-trash-2" aria-label="删除标签" @click="pendingDeleteLabelId = item.id" />
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- 新建/编辑标签集弹窗 -->
    <UModal v-model:open="setModalOpen" :title="editingSet ? '编辑标签集' : '新建标签集模板'" :ui="{ content: 'sm:max-w-md' }">
      <template #body>
        <form class="space-y-3.5" @submit.prevent="handleSaveSet">
          <UFormField label="标签集名称" required>
            <UInput v-model="setForm.name" size="sm" placeholder="例如：研发标签集、运维告警标签集" class="w-full" />
          </UFormField>
          <UFormField label="说明（可选）">
            <UInput v-model="setForm.description" size="sm" placeholder="适用项目说明" class="w-full" />
          </UFormField>
          <div class="flex justify-end gap-2 pt-2">
            <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="setModalOpen = false" />
            <UButton type="submit" size="sm" color="primary" :loading="setSubmitting" :disabled="!setForm.name.trim()" :label="editingSet ? '保存修改' : '创建标签集'" />
          </div>
        </form>
      </template>
    </UModal>

    <!-- 新建/编辑标签弹窗 -->
    <UModal v-model:open="labelModalOpen" :title="editingLabel ? '编辑标签' : '添加标签'" :ui="{ content: 'sm:max-w-md' }">
      <template #body>
        <form class="space-y-3.5" @submit.prevent="handleSaveLabel">
          <UFormField label="标签名称" required>
            <UInput v-model="labelForm.name" size="sm" placeholder="例如：Bug、Epic、needs-info" class="w-full" />
          </UFormField>
          <UFormField label="颜色">
            <div class="space-y-2">
              <div class="flex flex-wrap items-center gap-1.5">
                <button
                  v-for="preset in LABEL_COLOR_PRESETS"
                  :key="preset"
                  type="button"
                  class="size-6 rounded-lg border-2 transition-transform"
                  :class="labelForm.color.toLowerCase() === preset ? 'border-default scale-110' : 'border-transparent'"
                  :style="{ backgroundColor: preset }"
                  :aria-label="`选择颜色 ${preset}`"
                  @click="labelForm.color = preset"
                />
              </div>
              <UInput v-model="labelForm.color" size="sm" placeholder="#6366f1" class="w-36 font-mono" />
            </div>
          </UFormField>
          <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <UFormField label="互斥组标识（可选）" hint="同组内单选互斥">
              <UInput v-model="labelForm.groupKey" size="sm" placeholder="如 type" class="w-full font-mono" />
            </UFormField>
            <UFormField label="互斥组显示名（可选）">
              <UInput v-model="labelForm.groupName" size="sm" placeholder="如 类型" class="w-full" />
            </UFormField>
          </div>
          <UFormField label="描述（可选）">
            <UInput v-model="labelForm.description" size="sm" placeholder="简短说明该标签的使用场景" class="w-full" />
          </UFormField>
          <div class="flex justify-end gap-2 pt-2">
            <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="labelModalOpen = false" />
            <UButton type="submit" size="sm" color="primary" :loading="labelSubmitting" :disabled="!labelForm.name.trim()" :label="editingLabel ? '保存修改' : '添加标签'" />
          </div>
        </form>
      </template>
    </UModal>
  </WorkspaceSettingsShell>
</template>
