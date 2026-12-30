<script setup lang="ts">
import type { TaskLinkSemantics, TaskLinkTypeItem, TaskLinkTypeTemplate } from '~/types/atlas'
import { getLinkSemanticsLabel } from '~/utils/taskLinks'

const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const linkTypes = ref<TaskLinkTypeItem[]>([])
const templates = ref<TaskLinkTypeTemplate[]>([])
const loading = ref(false)
const applyingKey = ref<string | null>(null)
const disableOthers = ref(false)

const createForm = reactive({
  key: '',
  name: '',
  outwardLabel: '',
  inwardLabel: '',
  semantics: 'Directed' as TaskLinkSemantics,
  enforceAcyclic: true,
  color: '#3b82f6',
  sortOrder: 50
})
const creating = ref(false)

const editingId = ref<string | null>(null)
const editDraft = reactive({
  name: '',
  outwardLabel: '',
  inwardLabel: '',
  semantics: 'Directed' as TaskLinkSemantics,
  enforceAcyclic: true,
  color: '#64748b',
  sortOrder: 50,
  isEnabled: true
})
const savingEdit = ref(false)

const deleteTarget = ref<TaskLinkTypeItem | null>(null)
const cancelDeleteBtnRef = ref<{ $el?: HTMLElement } | HTMLElement | null>(null)
const deleteModalOpen = computed({
  get: () => deleteTarget.value !== null,
  set: (v: boolean) => { if (!v) deleteTarget.value = null }
})

function focusCancelDelete(e: Event) {
  e.preventDefault()
  nextTick(() => {
    const raw = cancelDeleteBtnRef.value
    const el = raw && '$el' in raw ? raw.$el : raw
    if (el instanceof HTMLElement) {
      el.focus()
    }
  })
}

const semanticsItems: Array<{ label: string; value: TaskLinkSemantics }> = (
  ['Blocking', 'Directed', 'Symmetric', 'Duplicate'] as TaskLinkSemantics[]
).map(value => ({ label: getLinkSemanticsLabel(value), value }))

async function loadData() {
  loading.value = true
  try {
    const [lt, tpl] = await Promise.all([
      api.listLinkTypes(true),
      api.listAdminLinkTypeTemplates()
    ])
    linkTypes.value = lt
    templates.value = tpl
  } catch (err) {
    toast.add({
      title: '加载关联类型失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadData()
})

async function handleApplyTemplate(templateKey: string) {
  applyingKey.value = templateKey
  try {
    linkTypes.value = await api.applyAdminLinkTypeTemplate({
      templateKey,
      disableOthers: disableOthers.value
    })
    await ws.refreshMetadata()
    toast.add({ title: '已套用关联类型模板', color: 'success' })
  } catch (err) {
    toast.add({
      title: '套用模板失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    applyingKey.value = null
  }
}

async function handleCreate() {
  creating.value = true
  try {
    await api.createAdminLinkType({
      key: createForm.key.trim(),
      name: createForm.name.trim(),
      outwardLabel: createForm.outwardLabel.trim(),
      inwardLabel: createForm.semantics === 'Symmetric'
        ? createForm.outwardLabel.trim()
        : createForm.inwardLabel.trim(),
      semantics: createForm.semantics,
      enforceAcyclic: createForm.semantics === 'Blocking'
        ? true
        : createForm.semantics === 'Directed'
          ? createForm.enforceAcyclic
          : false,
      color: createForm.color.trim() || '#64748b',
      sortOrder: Number.isFinite(Number(createForm.sortOrder)) ? Number(createForm.sortOrder) : 50
    })
    createForm.key = ''
    createForm.name = ''
    createForm.outwardLabel = ''
    createForm.inwardLabel = ''
    createForm.enforceAcyclic = true
    createForm.sortOrder = 50
    await Promise.all([loadData(), ws.refreshMetadata()])
    toast.add({ title: '已新增关联类型', color: 'success' })
  } catch (err) {
    toast.add({
      title: '新增失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    creating.value = false
  }
}

function startEdit(item: TaskLinkTypeItem) {
  editingId.value = item.id
  editDraft.name = item.name
  editDraft.outwardLabel = item.outwardLabel
  editDraft.inwardLabel = item.inwardLabel
  editDraft.semantics = item.semantics
  editDraft.enforceAcyclic = item.enforceAcyclic
  editDraft.color = item.color
  editDraft.sortOrder = item.sortOrder
  editDraft.isEnabled = item.isEnabled
}

async function saveEdit(item: TaskLinkTypeItem) {
  savingEdit.value = true
  try {
    const canEditSemantics = !item.isSystem && item.usageCount === 0
    const effectiveSemantics = canEditSemantics ? editDraft.semantics : item.semantics
    await api.updateAdminLinkType(item.id, {
      name: editDraft.name.trim(),
      outwardLabel: editDraft.outwardLabel.trim(),
      inwardLabel: effectiveSemantics === 'Symmetric' ? editDraft.outwardLabel.trim() : editDraft.inwardLabel.trim(),
      ...(canEditSemantics ? { semantics: effectiveSemantics } : {}),
      enforceAcyclic: effectiveSemantics === 'Blocking'
        ? true
        : effectiveSemantics === 'Directed'
          ? editDraft.enforceAcyclic
          : false,
      color: editDraft.color.trim() || '#64748b',
      sortOrder: Number.isFinite(Number(editDraft.sortOrder)) ? Number(editDraft.sortOrder) : item.sortOrder,
      isEnabled: editDraft.isEnabled
    })
    editingId.value = null
    await Promise.all([loadData(), ws.refreshMetadata()])
    toast.add({ title: '已保存修改', color: 'success' })
  } catch (err) {
    toast.add({
      title: '保存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    savingEdit.value = false
  }
}

async function toggleEnabled(item: TaskLinkTypeItem) {
  try {
    await api.updateAdminLinkType(item.id, { isEnabled: !item.isEnabled })
    await Promise.all([loadData(), ws.refreshMetadata()])
  } catch (err) {
    toast.add({
      title: '状态更新失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

async function confirmDelete() {
  if (!deleteTarget.value) return
  const target = deleteTarget.value
  deleteTarget.value = null
  try {
    await api.deleteAdminLinkType(target.id)
    await Promise.all([loadData(), ws.refreshMetadata()])
    toast.add({ title: '已删除关联类型', color: 'neutral' })
  } catch (err) {
    toast.add({
      title: '删除失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}
</script>

<template>
  <div class="space-y-6">
    <!-- 预设模板一键套用 -->
    <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
      <div class="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h2 class="text-sm font-semibold text-default">预设模板</h2>
          <p class="mt-0.5 text-xs text-muted">一键套用常见团队协作的关联类型组合。</p>
        </div>
        <UCheckbox
          v-model="disableOthers"
          label="套用模板时停用未包含的其他类型（含系统类型）"
          size="sm"
        />
      </div>

      <div class="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <div
          v-for="tpl in templates"
          :key="tpl.key"
          class="flex min-w-0 flex-col justify-between rounded-lg bg-elevated/30 p-3.5 gap-3"
        >
          <div class="space-y-1.5">
            <div class="text-sm font-medium text-default">{{ tpl.name }}</div>
            <p class="text-xs text-muted leading-relaxed">{{ tpl.description }}</p>
            <div class="flex flex-wrap gap-1 pt-1">
              <UBadge
                v-for="entry in tpl.items"
                :key="entry.key"
                size="xs"
                color="neutral"
                variant="soft"
                :label="entry.name"
              />
            </div>
          </div>
          <UButton
            size="xs"
            color="primary"
            variant="soft"
            :loading="applyingKey === tpl.key"
            label="套用模板"
            class="justify-center"
            @click="handleApplyTemplate(tpl.key)"
          />
        </div>
      </div>
    </section>

    <!-- 新增自定义关联类型 -->
    <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
      <div>
        <h2 class="text-sm font-semibold text-default">新增自定义关联类型</h2>
        <p class="mt-0.5 text-xs text-muted">自定义关联语义、正向/反向展示文案与是否开启防成环检查。</p>
      </div>

      <form class="space-y-3 rounded-lg bg-elevated/30 p-4" @submit.prevent="handleCreate">
        <div class="grid gap-3 sm:grid-cols-6 items-end">
          <UFormField label="Key" required class="sm:col-span-1">
            <UInput v-model="createForm.key" size="xs" placeholder="causes" class="w-full font-mono" />
          </UFormField>
          <UFormField label="名称" required class="sm:col-span-1">
            <UInput v-model="createForm.name" size="xs" placeholder="导致" class="w-full" />
          </UFormField>
          <UFormField label="正向文案" required class="sm:col-span-1">
            <UInput v-model="createForm.outwardLabel" size="xs" placeholder="导致" class="w-full" />
          </UFormField>
          <UFormField label="反向文案" :required="createForm.semantics !== 'Symmetric'" class="sm:col-span-1">
            <UInput
              v-model="createForm.inwardLabel"
              size="xs"
              :disabled="createForm.semantics === 'Symmetric'"
              placeholder="由…导致"
              class="w-full"
            />
          </UFormField>
          <UFormField label="语义" class="sm:col-span-1">
            <USelect v-model="createForm.semantics" :items="semanticsItems" size="xs" class="w-full" />
          </UFormField>
          <UFormField label="颜色" class="sm:col-span-1">
            <UInput v-model="createForm.color" size="xs" placeholder="#3b82f6" class="w-full font-mono" />
          </UFormField>
        </div>
        <div class="flex flex-wrap items-center justify-between gap-2">
          <div class="flex flex-wrap items-center gap-4">
            <UFormField label="排序" class="w-24">
              <UInput v-model.number="createForm.sortOrder" type="number" size="xs" class="w-full tabular-nums" />
            </UFormField>
            <UCheckbox
              v-if="createForm.semantics === 'Directed'"
              v-model="createForm.enforceAcyclic"
              label="防成环（DAG）"
              size="sm"
              class="mt-5"
            />
            <span v-else-if="createForm.semantics === 'Blocking'" class="mt-5 text-xs text-muted">
              阻塞语义固定开启防成环
            </span>
          </div>
          <UButton
            type="submit"
            size="xs"
            color="primary"
            :loading="creating"
            :disabled="!createForm.key.trim() || !createForm.name.trim() || !createForm.outwardLabel.trim() || (createForm.semantics !== 'Symmetric' && !createForm.inwardLabel.trim())"
            label="新增"
            class="shrink-0"
          />
        </div>
      </form>
    </section>

    <!-- 关联类型列表 -->
    <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
      <div class="flex items-center gap-2">
        <h2 class="text-sm font-semibold text-default">关联类型列表</h2>
        <span class="text-xs tabular-nums text-muted">{{ linkTypes.length }}</span>
      </div>

      <div
        tabindex="0"
        role="region"
        aria-label="任务关联类型列表"
        class="overflow-x-auto rounded-lg focus:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      >
        <table class="w-full text-left text-xs">
          <thead class="border-b border-default bg-elevated/40 text-muted">
            <tr>
              <th class="px-3 py-2 font-medium">名称 / Key</th>
              <th class="px-3 py-2 font-medium">正向文案</th>
              <th class="px-3 py-2 font-medium">反向文案</th>
              <th class="px-3 py-2 font-medium">语义</th>
              <th class="px-3 py-2 font-medium">使用数</th>
              <th class="px-3 py-2 font-medium">状态</th>
              <th class="px-3 py-2 font-medium text-right">操作</th>
            </tr>
          </thead>
          <tbody class="divide-y divide-default/60">
            <tr v-if="loading && linkTypes.length === 0">
              <td colspan="7" class="px-3 py-4 text-center text-muted">加载中…</td>
            </tr>
            <tr v-for="item in linkTypes" :key="item.id">
              <template v-if="editingId === item.id">
                <td class="px-3 py-2 space-y-1.5">
                  <UInput v-model="editDraft.name" size="xs" class="w-28" aria-label="名称" />
                  <div class="flex items-center gap-1.5">
                    <UInput v-model="editDraft.color" size="xs" class="w-20 font-mono" placeholder="#3b82f6" aria-label="颜色" />
                    <UInput v-model.number="editDraft.sortOrder" type="number" size="xs" class="w-16 tabular-nums" aria-label="排序" />
                  </div>
                </td>
                <td class="px-3 py-2 align-top">
                  <UInput v-model="editDraft.outwardLabel" size="xs" class="w-28" aria-label="正向文案" />
                </td>
                <td class="px-3 py-2 align-top">
                  <UInput
                    v-model="editDraft.inwardLabel"
                    size="xs"
                    :disabled="(!item.isSystem && item.usageCount === 0 ? editDraft.semantics : item.semantics) === 'Symmetric'"
                    class="w-28"
                    aria-label="反向文案"
                  />
                </td>
                <td class="px-3 py-2 align-top space-y-1.5">
                  <USelect
                    v-if="!item.isSystem && item.usageCount === 0"
                    v-model="editDraft.semantics"
                    :items="semanticsItems"
                    size="xs"
                    class="w-40"
                    aria-label="语义"
                  />
                  <span v-else class="text-muted">{{ getLinkSemanticsLabel(item.semantics) }}</span>
                  <UCheckbox
                    v-if="(!item.isSystem && item.usageCount === 0 ? editDraft.semantics : item.semantics) === 'Directed'"
                    v-model="editDraft.enforceAcyclic"
                    label="防成环"
                    size="sm"
                  />
                </td>
                <td class="px-3 py-2 align-top tabular-nums text-muted">{{ item.usageCount }}</td>
                <td class="px-3 py-2 align-top">
                  <UCheckbox v-model="editDraft.isEnabled" label="启用" size="sm" />
                </td>
                <td class="px-3 py-2 align-top text-right whitespace-nowrap space-x-1">
                  <UButton size="xs" color="primary" :loading="savingEdit" label="保存" @click="saveEdit(item)" />
                  <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="editingId = null" />
                </td>
              </template>
              <template v-else>
                <td class="px-3 py-2.5">
                  <div class="flex items-center gap-1.5">
                    <span class="size-2.5 rounded-full shrink-0" :style="{ backgroundColor: item.color }" />
                    <span class="font-medium text-default">{{ item.name }}</span>
                    <span class="font-mono text-muted">({{ item.key }})</span>
                    <UBadge v-if="item.isSystem" size="xs" color="neutral" variant="outline" label="系统" />
                  </div>
                </td>
                <td class="px-3 py-2.5 text-default">{{ item.outwardLabel }}</td>
                <td class="px-3 py-2.5 text-default">{{ item.inwardLabel }}</td>
                <td class="px-3 py-2.5 text-muted">{{ getLinkSemanticsLabel(item.semantics) }}</td>
                <td class="px-3 py-2.5 tabular-nums text-muted">{{ item.usageCount }}</td>
                <td class="px-3 py-2.5">
                  <UBadge
                    size="xs"
                    :color="item.isEnabled ? 'success' : 'neutral'"
                    variant="soft"
                    :label="item.isEnabled ? '启用' : '停用'"
                  />
                </td>
                <td class="px-3 py-2.5 text-right whitespace-nowrap space-x-1.5">
                  <UButton size="xs" color="neutral" variant="soft" label="编辑" @click="startEdit(item)" />
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    :label="item.isEnabled ? '停用' : '启用'"
                    @click="toggleEnabled(item)"
                  />
                  <UButton
                    v-if="!item.isSystem && item.usageCount === 0"
                    size="xs"
                    color="error"
                    variant="ghost"
                    label="删除"
                    @click="deleteTarget = item"
                  />
                </td>
              </template>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <UModal
      v-model:open="deleteModalOpen"
      title="删除关联类型"
      :content="{ onOpenAutoFocus: focusCancelDelete }"
    >
      <template #body>
        <p class="text-sm text-default">
          确认删除关联类型 <span class="font-medium">{{ deleteTarget?.name }}</span>（<span class="font-mono">{{ deleteTarget?.key }}</span>）？
        </p>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton ref="cancelDeleteBtnRef" color="neutral" variant="ghost" label="取消" @click="deleteTarget = null" />
          <UButton color="error" label="确认删除" @click="confirmDelete" />
        </div>
      </template>
    </UModal>
  </div>
</template>
