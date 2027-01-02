<script setup lang="ts">
import type { WorkspaceGroupItem, WorkspaceMemberItem } from '~/types/atlas'

const props = defineProps<{
  workspaceId: string
  members: WorkspaceMemberItem[]
  canManage: boolean
}>()

const api = useAtlasApi()
const toast = useToast()

const groups = ref<WorkspaceGroupItem[]>([])
const loading = ref(false)
const loadError = ref<string | null>(null)
const busyGroupId = ref<string | null>(null)
const confirmDeleteId = ref<string | null>(null)

const createOpen = ref(false)
const createSubmitting = ref(false)
const createForm = reactive({ name: '', description: '' })

const editingGroupId = ref<string | null>(null)
const editForm = reactive({ name: '', description: '' })
const addMemberDraft = reactive<Record<string, string | undefined>>({})

async function loadGroups() {
  if (!props.workspaceId) return
  loading.value = true
  loadError.value = null
  try {
    groups.value = await api.listWorkspaceGroups(props.workspaceId)
  } catch (err) {
    groups.value = []
    loadError.value = err instanceof Error ? err.message : '读取用户组失败'
  } finally {
    loading.value = false
  }
}

watch(
  () => props.workspaceId,
  (id) => {
    if (id) void loadGroups()
    else groups.value = []
  },
  { immediate: true }
)

function availableMemberItems(group: WorkspaceGroupItem) {
  const existing = new Set(group.members.map(m => m.principalId))
  return props.members
    .filter(m => !existing.has(m.principalId))
    .map(m => ({
      label: m.kind === 'Agent' ? `${m.displayName} (Agent)` : m.displayName,
      value: m.principalId
    }))
}

async function handleCreate() {
  const name = createForm.name.trim()
  if (!name || createSubmitting.value) return
  createSubmitting.value = true
  try {
    await api.createWorkspaceGroup(props.workspaceId, {
      name,
      description: createForm.description.trim() || null
    })
    createOpen.value = false
    createForm.name = ''
    createForm.description = ''
    toast.add({ title: `已创建用户组「${name}」`, color: 'success' })
    await loadGroups()
  } catch (err) {
    toast.add({
      title: '创建用户组失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    createSubmitting.value = false
  }
}

function startEdit(group: WorkspaceGroupItem) {
  editingGroupId.value = group.id
  editForm.name = group.name
  editForm.description = group.description ?? ''
}

async function handleSaveEdit(group: WorkspaceGroupItem) {
  const name = editForm.name.trim()
  if (!name) return
  busyGroupId.value = group.id
  try {
    await api.updateWorkspaceGroup(props.workspaceId, group.id, {
      name,
      description: editForm.description.trim() || null
    })
    editingGroupId.value = null
    toast.add({ title: '已更新用户组信息', color: 'success' })
    await loadGroups()
  } catch (err) {
    toast.add({
      title: '更新用户组失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    busyGroupId.value = null
  }
}

async function handleDelete(group: WorkspaceGroupItem) {
  busyGroupId.value = group.id
  try {
    await api.deleteWorkspaceGroup(props.workspaceId, group.id)
    confirmDeleteId.value = null
    toast.add({ title: `已删除用户组「${group.name}」`, color: 'neutral' })
    await loadGroups()
  } catch (err) {
    toast.add({
      title: '删除用户组失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    busyGroupId.value = null
  }
}

async function handleAddMember(group: WorkspaceGroupItem) {
  const principalId = addMemberDraft[group.id]
  if (!principalId) return
  busyGroupId.value = group.id
  try {
    await api.addWorkspaceGroupMember(props.workspaceId, group.id, principalId)
    addMemberDraft[group.id] = undefined
    toast.add({ title: '已将成员加入用户组', color: 'success' })
    await loadGroups()
  } catch (err) {
    toast.add({
      title: '添加组成员失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    busyGroupId.value = null
  }
}

async function handleRemoveMember(group: WorkspaceGroupItem, principalId: string) {
  busyGroupId.value = group.id
  try {
    await api.removeWorkspaceGroupMember(props.workspaceId, group.id, principalId)
    toast.add({ title: '已从用户组移出成员', color: 'neutral' })
    await loadGroups()
  } catch (err) {
    toast.add({
      title: '移出组成员失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    busyGroupId.value = null
  }
}
</script>

<template>
  <section class="space-y-4 border-t border-default/60 pt-6">
    <div class="flex flex-wrap items-center justify-between gap-2">
      <div>
        <div class="flex items-center gap-2">
          <h2 class="text-sm font-semibold text-default">工作区用户组</h2>
          <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums">{{ groups.length }} 组</UBadge>
        </div>
        <p class="mt-0.5 text-xs text-muted">
          用户组可用于项目共享授权 (ACL) 以及权限方案中的组规则（同层组冲突遵循拒绝优先）。
        </p>
      </div>
      <UButton
        v-if="canManage"
        size="xs"
        color="primary"
        variant="soft"
        icon="i-lucide-plus"
        label="新建用户组"
        @click="createOpen = true"
      />
    </div>

    <UAlert v-if="loadError" color="error" variant="subtle" icon="i-lucide-alert-circle" :title="loadError" />

    <div v-if="loading && groups.length === 0" class="space-y-2">
      <USkeleton v-for="n in 2" :key="n" class="h-16 w-full rounded-lg" />
    </div>

    <div v-else-if="groups.length === 0" class="rounded-lg bg-elevated/30 px-4 py-6 text-center text-xs text-muted">
      暂无用户组，创建后可在「权限方案」与项目「共享与授权」中按组分配权限。
    </div>

    <div v-else class="divide-y divide-default/60">
      <article v-for="group in groups" :key="group.id" class="space-y-3 py-4 first:pt-1">
        <div v-if="editingGroupId === group.id" class="flex flex-col gap-2 sm:flex-row sm:items-center">
          <UInput v-model="editForm.name" size="sm" placeholder="用户组名称" class="sm:w-48" />
          <UInput v-model="editForm.description" size="sm" placeholder="说明（可选）" class="min-w-0 flex-1" />
          <div class="flex shrink-0 items-center gap-1.5">
            <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="editingGroupId = null" />
            <UButton
              size="xs"
              color="primary"
              label="保存"
              :loading="busyGroupId === group.id"
              :disabled="!editForm.name.trim()"
              @click="handleSaveEdit(group)"
            />
          </div>
        </div>

        <div v-else class="flex flex-wrap items-start justify-between gap-2">
          <div class="min-w-0 space-y-0.5">
            <div class="flex flex-wrap items-center gap-2">
              <span class="text-sm font-semibold text-default break-words">{{ group.name }}</span>
              <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums">{{ group.memberCount }} 人</UBadge>
            </div>
            <p v-if="group.description" class="text-xs text-muted break-words">{{ group.description }}</p>
          </div>

          <div v-if="canManage" class="flex shrink-0 items-center gap-1.5">
            <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-pencil" label="编辑" @click="startEdit(group)" />
            <template v-if="confirmDeleteId === group.id">
              <UButton size="xs" color="neutral" variant="ghost" label="取消" @click="confirmDeleteId = null" />
              <UButton
                size="xs"
                color="error"
                variant="solid"
                label="确认删除"
                :loading="busyGroupId === group.id"
                @click="handleDelete(group)"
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
              @click="confirmDeleteId = group.id"
            />
          </div>
        </div>

        <div class="flex flex-wrap items-center gap-1.5">
          <span v-if="group.members.length === 0" class="text-xs text-muted">暂无成员</span>
          <div
            v-for="m in group.members"
            :key="m.principalId"
            class="inline-flex items-center gap-1 rounded-md bg-elevated/60 px-2 py-1 text-xs text-default"
          >
            <span class="truncate max-w-40">{{ m.displayName }}</span>
            <UBadge v-if="m.kind === 'Agent'" color="primary" variant="subtle" size="xs">Agent</UBadge>
            <button
              v-if="canManage"
              type="button"
              class="ml-0.5 text-muted hover:text-error"
              :disabled="busyGroupId === group.id"
              :aria-label="`从 ${group.name} 移出 ${m.displayName}`"
              @click="handleRemoveMember(group, m.principalId)"
            >
              <UIcon name="i-lucide-x" class="size-3.5" />
            </button>
          </div>
        </div>

        <div v-if="canManage && availableMemberItems(group).length > 0" class="flex flex-col gap-2 sm:flex-row sm:items-center">
          <USelect
            v-model="addMemberDraft[group.id]"
            :items="availableMemberItems(group)"
            placeholder="选择成员加入该组"
            size="xs"
            class="w-full sm:w-64"
          />
          <UButton
            size="xs"
            color="neutral"
            variant="soft"
            icon="i-lucide-user-plus"
            label="加入组"
            :loading="busyGroupId === group.id"
            :disabled="!addMemberDraft[group.id]"
            @click="handleAddMember(group)"
          />
        </div>
      </article>
    </div>

    <UModal v-model:open="createOpen" title="新建工作区用户组" :ui="{ content: 'sm:max-w-md' }">
      <template #body>
        <form class="space-y-3.5" @submit.prevent="handleCreate">
          <UFormField label="用户组名称" required>
            <UInput v-model="createForm.name" size="sm" placeholder="例如：核心研发组、外包审核组" class="w-full" />
          </UFormField>
          <UFormField label="说明（可选）">
            <UInput v-model="createForm.description" size="sm" placeholder="简述该组的用途" class="w-full" />
          </UFormField>
          <div class="flex justify-end gap-2 pt-2">
            <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="createOpen = false" />
            <UButton
              type="submit"
              size="sm"
              color="primary"
              label="创建用户组"
              :loading="createSubmitting"
              :disabled="!createForm.name.trim()"
            />
          </div>
        </form>
      </template>
    </UModal>
  </section>
</template>
