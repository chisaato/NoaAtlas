<script setup lang="ts">
import {
  WORKSPACE_ROLE_META,
  type PrincipalItem,
  type WorkspaceItem,
  type WorkspaceMemberItem,
  type WorkspaceRole
} from '~/types/atlas'

const props = defineProps<{
  open: boolean
  mode: 'create' | 'manage'
  workspace: WorkspaceItem | null
  principals: PrincipalItem[]
  currentPrincipalId?: string | null
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  created: [workspace: WorkspaceItem]
  updated: [workspace: WorkspaceItem]
  deleted: [workspaceId: string]
}>()

const api = useAtlasApi()
const toast = useToast()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const form = reactive({
  name: '',
  slug: '',
  description: ''
})

const saving = ref(false)
const members = ref<WorkspaceMemberItem[]>([])
const loadingMembers = ref(false)
const memberBusyId = ref<string | null>(null)

// 添加成员表单状态（USelect 选项严禁出现空字符串 value，未选态用 undefined）
const selectedPrincipalId = ref<string | undefined>(undefined)
const manualPrincipalId = ref('')
const newMemberRole = ref<WorkspaceRole>('Member')
const addingMember = ref(false)

// 删除工作区二次确认状态
const confirmDeleteOpen = ref(false)
const deleting = ref(false)

const myRole = computed<WorkspaceRole>(() => props.workspace?.myRole ?? 'Guest')
const isOwner = computed(() => myRole.value === 'Owner')
const canManage = computed(() => myRole.value === 'Owner' || myRole.value === 'Admin')
const canDelete = computed(() => isOwner.value && Boolean(props.workspace) && !props.workspace?.isDefault)

const modalTitle = computed(() => {
  if (props.mode === 'create') return '新建工作区'
  return `工作区设置 · ${props.workspace?.name ?? ''}`
})

// 根据工作区名称生成可读的 Slug 建议
const suggestedSlug = computed(() => {
  const raw = form.name.trim().toLowerCase()
  if (!raw) return ''
  return raw
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 48)
})

const assignableRoleItems = computed<Array<{ label: string; value: WorkspaceRole }>>(() => {
  if (isOwner.value) {
    return [
      { label: `${WORKSPACE_ROLE_META.Owner.label} (Owner)`, value: 'Owner' },
      { label: `${WORKSPACE_ROLE_META.Admin.label} (Admin)`, value: 'Admin' },
      { label: `${WORKSPACE_ROLE_META.Member.label} (Member)`, value: 'Member' },
      { label: `${WORKSPACE_ROLE_META.Guest.label} (Guest)`, value: 'Guest' }
    ]
  }
  return [
    { label: `${WORKSPACE_ROLE_META.Member.label} (Member)`, value: 'Member' },
    { label: `${WORKSPACE_ROLE_META.Guest.label} (Guest)`, value: 'Guest' }
  ]
})

const availablePrincipalItems = computed(() => {
  const existingIds = new Set(members.value.map(m => m.principalId))
  return props.principals
    .filter(p => !existingIds.has(p.id))
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
})

const effectiveAddPrincipalId = computed(() =>
  selectedPrincipalId.value || manualPrincipalId.value.trim()
)

function canEditMember(member: WorkspaceMemberItem): boolean {
  if (!canManage.value) return false
  if (isOwner.value) {
    // 防止所有者在界面误将自己降级或移除
    return member.principalId !== props.currentPrincipalId
  }
  // Admin 仅可操作 Member / Guest
  return member.role === 'Member' || member.role === 'Guest'
}

async function loadMembers() {
  if (props.mode !== 'manage' || !props.workspace) {
    members.value = []
    return
  }
  loadingMembers.value = true
  try {
    members.value = await api.listWorkspaceMembers(props.workspace.id)
  } catch (err) {
    members.value = []
    toast.add({
      title: '读取成员列表失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    loadingMembers.value = false
  }
}

watch(
  () => [props.open, props.mode, props.workspace?.id] as const,
  ([opened, mode]) => {
    if (!opened) return
    confirmDeleteOpen.value = false
    selectedPrincipalId.value = undefined
    manualPrincipalId.value = ''
    newMemberRole.value = 'Member'

    if (mode === 'manage' && props.workspace) {
      form.name = props.workspace.name
      form.slug = props.workspace.slug
      form.description = props.workspace.description ?? ''
      void loadMembers()
    } else {
      form.name = ''
      form.slug = ''
      form.description = ''
      members.value = []
    }
  }
)

watch(selectedPrincipalId, (val) => {
  if (val) {
    manualPrincipalId.value = ''
  }
})

function applySuggestedSlug() {
  if (suggestedSlug.value) {
    form.slug = suggestedSlug.value
  }
}

async function handleSubmitInfo() {
  if (!form.name.trim()) return

  if (props.mode === 'create') {
    saving.value = true
    try {
      const created = await api.createWorkspace({
        name: form.name.trim(),
        slug: form.slug.trim() || null,
        description: form.description.trim() || null
      })
      toast.add({ title: `已创建工作区「${created.name}」`, color: 'success' })
      isOpen.value = false
      emit('created', created)
    } catch (err) {
      toast.add({
        title: '创建工作区失败',
        description: err instanceof Error ? err.message : '未知错误',
        color: 'error'
      })
    } finally {
      saving.value = false
    }
    return
  }

  if (!props.workspace || !canManage.value) return
  saving.value = true
  try {
    const updated = await api.updateWorkspace(props.workspace.id, {
      name: form.name.trim(),
      slug: form.slug.trim() || undefined,
      description: form.description.trim()
    })
    toast.add({ title: '工作区设置已保存', color: 'success' })
    emit('updated', updated)
  } catch (err) {
    toast.add({
      title: '保存工作区设置失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}

async function handleUpdateMemberRole(member: WorkspaceMemberItem, role: WorkspaceRole) {
  if (!props.workspace || member.role === role) return
  memberBusyId.value = member.principalId
  try {
    await api.upsertWorkspaceMember(props.workspace.id, member.principalId, { role })
    await loadMembers()
    emit('updated', props.workspace)
    toast.add({ title: `已更新 ${member.displayName} 的角色`, color: 'success' })
  } catch (err) {
    toast.add({
      title: '修改角色失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    memberBusyId.value = null
  }
}

async function handleRemoveMember(member: WorkspaceMemberItem) {
  if (!props.workspace) return
  memberBusyId.value = member.principalId
  try {
    await api.removeWorkspaceMember(props.workspace.id, member.principalId)
    await loadMembers()
    emit('updated', props.workspace)
    toast.add({ title: `已移出成员 ${member.displayName}`, color: 'neutral' })
  } catch (err) {
    toast.add({
      title: '移出成员失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    memberBusyId.value = null
  }
}

async function handleAddMember() {
  if (!props.workspace || !effectiveAddPrincipalId.value) return
  addingMember.value = true
  try {
    await api.upsertWorkspaceMember(props.workspace.id, effectiveAddPrincipalId.value, {
      role: newMemberRole.value
    })
    selectedPrincipalId.value = undefined
    manualPrincipalId.value = ''
    newMemberRole.value = 'Member'
    await loadMembers()
    emit('updated', props.workspace)
    toast.add({ title: '成员已加入工作区', color: 'success' })
  } catch (err) {
    toast.add({
      title: '添加成员失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    addingMember.value = false
  }
}

async function handleDeleteWorkspace() {
  if (!props.workspace || !canDelete.value) return
  deleting.value = true
  try {
    const targetId = props.workspace.id
    const targetName = props.workspace.name
    await api.deleteWorkspace(targetId)
    toast.add({ title: `已删除工作区「${targetName}」`, color: 'neutral' })
    isOpen.value = false
    emit('deleted', targetId)
  } catch (err) {
    toast.add({
      title: '删除工作区失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    deleting.value = false
  }
}
</script>

<template>
  <UModal v-model:open="isOpen" :title="modalTitle" :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <div class="space-y-5">
        <!-- 基本信息 -->
        <form class="space-y-3.5" @submit.prevent="handleSubmitInfo">
          <div v-if="mode === 'manage' && workspace" class="flex flex-wrap items-center gap-2">
            <UBadge :color="WORKSPACE_ROLE_META[workspace.myRole].color" variant="soft" size="sm">
              我的角色：{{ WORKSPACE_ROLE_META[workspace.myRole].label }}
            </UBadge>
            <UBadge v-if="workspace.isDefault" color="neutral" variant="subtle" size="sm">
              默认工作区
            </UBadge>
            <span class="text-xs text-muted">
              {{ workspace.memberCount }} 位成员 · {{ workspace.projectCount }} 个项目
            </span>
          </div>

          <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <UFormField label="工作区名称" required>
              <UInput
                v-model="form.name"
                placeholder="例如：研发团队 / 个人事务"
                :disabled="mode === 'manage' && !canManage"
                :ui="{ base: 'text-base sm:text-sm' }"
                class="w-full"
              />
            </UFormField>

            <UFormField label="Slug（URL 标识）">
              <div class="flex items-center gap-1.5">
                <UInput
                  v-model="form.slug"
                  :placeholder="mode === 'create' ? (suggestedSlug || '留空将自动生成') : 'workspace-slug'"
                  :disabled="mode === 'manage' && !canManage"
                  :ui="{ base: 'text-base sm:text-sm font-mono' }"
                  class="min-w-0 flex-1"
                />
                <UButton
                  v-if="mode === 'create' && suggestedSlug && !form.slug"
                  size="xs"
                  color="neutral"
                  variant="soft"
                  label="采用建议"
                  class="shrink-0"
                  @click="applySuggestedSlug"
                />
              </div>
            </UFormField>
          </div>

          <UFormField label="描述">
            <UTextarea
              v-model="form.description"
              :rows="2"
              placeholder="可选说明..."
              :disabled="mode === 'manage' && !canManage"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </UFormField>

          <p v-if="mode === 'manage' && !canManage" class="text-xs text-muted">
            当前角色仅支持查看工作区信息，如需修改请联系工作区管理员或所有者。
          </p>

          <div v-if="mode === 'create' || canManage" class="flex flex-col sm:flex-row sm:justify-end gap-2 pt-1">
            <UButton
              v-if="mode === 'create'"
              color="neutral"
              variant="ghost"
              label="取消"
              class="justify-center"
              @click="isOpen = false"
            />
            <UButton
              type="submit"
              color="primary"
              :loading="saving"
              :disabled="!form.name.trim()"
              :label="mode === 'create' ? '创建并切换' : '保存基本信息'"
              class="justify-center"
            />
          </div>
        </form>

        <!-- 成员与角色管理（仅 manage 模式） -->
        <div v-if="mode === 'manage' && workspace" class="space-y-3 border-t border-default pt-4">
          <div class="flex items-center justify-between gap-2">
            <div class="text-xs font-semibold text-default">成员与角色</div>
            <span class="text-xs text-muted tabular-nums">{{ members.length }} 人</span>
          </div>

          <div v-if="loadingMembers" class="space-y-2">
            <USkeleton class="h-10 w-full" />
            <USkeleton class="h-10 w-full" />
          </div>

          <div v-else-if="members.length === 0" class="rounded-md border border-default px-3 py-4 text-center text-xs text-muted">
            暂无成员记录
          </div>

          <div v-else class="rounded-md border border-default divide-y divide-default max-h-60 overflow-y-auto">
            <div
              v-for="member in members"
              :key="member.principalId"
              class="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 px-3 py-2 text-xs"
            >
              <div class="min-w-0">
                <div class="flex items-center gap-1.5 min-w-0">
                  <span class="font-medium text-default truncate">{{ member.displayName }}</span>
                  <UBadge v-if="member.kind === 'Agent'" color="primary" variant="subtle" size="xs" class="shrink-0">
                    Agent
                  </UBadge>
                  <UBadge v-if="member.principalId === currentPrincipalId" color="neutral" variant="soft" size="xs" class="shrink-0">
                    我
                  </UBadge>
                </div>
                <div v-if="member.username || member.email" class="mt-0.5 truncate text-xs text-muted">
                  {{ member.username ? `@${member.username}` : '' }}{{ member.username && member.email ? ' · ' : '' }}{{ member.email || '' }}
                </div>
              </div>

              <div class="flex items-center gap-2 shrink-0">
                <template v-if="canEditMember(member)">
                  <USelect
                    :model-value="member.role"
                    :items="assignableRoleItems"
                    size="xs"
                    :disabled="memberBusyId === member.principalId"
                    class="w-36"
                    aria-label="修改成员角色"
                    @update:model-value="(val) => handleUpdateMemberRole(member, val as WorkspaceRole)"
                  />
                  <UButton
                    size="xs"
                    color="error"
                    variant="ghost"
                    icon="i-lucide-user-minus"
                    :loading="memberBusyId === member.principalId"
                    aria-label="移出成员"
                    @click="handleRemoveMember(member)"
                  />
                </template>
                <UBadge
                  v-else
                  :color="WORKSPACE_ROLE_META[member.role].color"
                  variant="soft"
                  size="xs"
                >
                  {{ WORKSPACE_ROLE_META[member.role].label }}
                </UBadge>
              </div>
            </div>
          </div>

          <!-- 添加成员 -->
          <div v-if="canManage" class="space-y-2 rounded-md border border-default bg-elevated/30 p-3">
            <div class="text-xs font-medium text-default">添加成员</div>
            <div class="flex flex-col sm:flex-row gap-2">
              <USelect
                v-if="availablePrincipalItems.length > 0"
                v-model="selectedPrincipalId"
                :items="availablePrincipalItems"
                placeholder="从已知成员选择"
                size="sm"
                class="w-full sm:flex-1"
              />
              <UInput
                v-model="manualPrincipalId"
                :placeholder="availablePrincipalItems.length > 0 ? '或输入 Principal ID' : '输入 Principal ID (UUID)'"
                size="sm"
                :ui="{ base: 'text-base sm:text-sm font-mono' }"
                class="w-full sm:flex-1"
                @focus="selectedPrincipalId = undefined"
              />
            </div>
            <div class="flex flex-col sm:flex-row sm:items-center gap-2">
              <USelect
                v-model="newMemberRole"
                :items="assignableRoleItems"
                size="sm"
                class="w-full sm:w-44"
              />
              <UButton
                size="sm"
                color="primary"
                variant="soft"
                icon="i-lucide-user-plus"
                label="添加成员"
                :loading="addingMember"
                :disabled="!effectiveAddPrincipalId"
                class="justify-center sm:ml-auto"
                @click="handleAddMember"
              />
            </div>
          </div>
        </div>

        <!-- 危险区域：Owner 删除非默认工作区 -->
        <div v-if="mode === 'manage' && canDelete && workspace" class="space-y-2.5 border-t border-default pt-4">
          <div class="text-xs font-semibold text-error">危险操作</div>

          <div
            v-if="!confirmDeleteOpen"
            class="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 rounded-md border border-error/30 bg-error/5 px-3 py-2.5"
          >
            <div class="text-xs text-muted">
              删除工作区将移除该工作区及其成员关系，操作不可撤销。
            </div>
            <UButton
              size="xs"
              color="error"
              variant="soft"
              icon="i-lucide-trash-2"
              label="删除工作区"
              class="shrink-0 justify-center"
              @click="confirmDeleteOpen = true"
            />
          </div>

          <div
            v-else
            class="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 rounded-md border border-error/50 bg-error/10 px-3 py-2.5"
          >
            <div class="text-xs font-medium text-error">
              确认删除工作区「{{ workspace.name }}」？
            </div>
            <div class="flex items-center gap-2 shrink-0">
              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                label="取消"
                :disabled="deleting"
                @click="confirmDeleteOpen = false"
              />
              <UButton
                size="xs"
                color="error"
                variant="solid"
                label="确认删除"
                :loading="deleting"
                @click="handleDeleteWorkspace"
              />
            </div>
          </div>
        </div>
      </div>
    </template>
  </UModal>
</template>
