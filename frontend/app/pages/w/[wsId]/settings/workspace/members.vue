<script setup lang="ts">
import {
  WORKSPACE_ROLE_META,
  type PrincipalLookupItem,
  type WorkspaceMemberItem,
  type WorkspaceRole
} from '~/types/atlas'
import {
  canEditWorkspaceMember,
  canManageWorkspaceRole,
  getAssignableWorkspaceRoles
} from '~/utils/workspacePermissions'
import { getWorkspacePath } from '~/utils/workspaceRoutes'

useHead({
  title: '成员与角色 · 设置 · Noa.Atlas'
})

const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const members = ref<WorkspaceMemberItem[]>([])
const loadingMembers = ref(false)
const memberBusyId = ref<string | null>(null)
const pendingRemoveId = ref<string | null>(null)
const searchQuery = ref('')

// 添加成员表单状态（USelect 未选态使用 undefined）
const selectedPrincipalId = ref<string | undefined>(undefined)
const manualPrincipalId = ref('')
const lookupQuery = ref('')
const lookupLoading = ref(false)
const lookupResult = ref<PrincipalLookupItem | null>(null)
const lookupNotFound = ref(false)
const newMemberRole = ref<WorkspaceRole>('Member')
const addingMember = ref(false)

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const currentPrincipalId = computed(() => ws.meta.value.me?.principalId ?? null)
const myRole = computed<WorkspaceRole>(() => activeWorkspace.value?.myRole ?? 'Guest')
const isGuestWorkspace = computed(() => myRole.value === 'Guest')
const canManage = computed(() => canManageWorkspaceRole(myRole.value))

const assignableRoleItems = computed<Array<{ label: string; value: WorkspaceRole }>>(() =>
  getAssignableWorkspaceRoles(myRole.value).map(role => ({
    label: `${WORKSPACE_ROLE_META[role].label} (${role})`,
    value: role
  }))
)

const availablePrincipalItems = computed(() => {
  const existingIds = new Set(members.value.map(m => m.principalId))
  return ws.meta.value.principals
    .filter(p => !existingIds.has(p.id))
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
})

const effectiveAddPrincipalId = computed(() =>
  selectedPrincipalId.value || lookupResult.value?.principalId || manualPrincipalId.value.trim()
)

async function handleLookupMember() {
  const q = lookupQuery.value.trim()
  if (!q) return
  lookupLoading.value = true
  lookupNotFound.value = false
  lookupResult.value = null
  try {
    const found = await api.lookupPrincipal(q)
    if (!found) {
      lookupNotFound.value = true
      return
    }
    lookupResult.value = found
    selectedPrincipalId.value = undefined
    manualPrincipalId.value = ''
  } catch (err) {
    toast.add({
      title: '查找用户失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    lookupLoading.value = false
  }
}

const filteredMembers = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  if (!q) return members.value
  return members.value.filter(m =>
    m.displayName.toLowerCase().includes(q)
    || (m.username?.toLowerCase().includes(q) ?? false)
    || (m.email?.toLowerCase().includes(q) ?? false)
  )
})

function isMemberEditable(member: WorkspaceMemberItem): boolean {
  return canEditWorkspaceMember(myRole.value, currentPrincipalId.value, member)
}

async function loadMembers(workspaceId: string) {
  if (isGuestWorkspace.value) {
    members.value = []
    loadingMembers.value = false
    return
  }
  loadingMembers.value = true
  pendingRemoveId.value = null
  try {
    members.value = await api.listWorkspaceMembers(workspaceId)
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
  [() => activeWorkspace.value?.id, isGuestWorkspace],
  ([id]) => {
    selectedPrincipalId.value = undefined
    manualPrincipalId.value = ''
    lookupQuery.value = ''
    lookupResult.value = null
    lookupNotFound.value = false
    newMemberRole.value = 'Member'
    searchQuery.value = ''
    pendingRemoveId.value = null
    if (id && !isGuestWorkspace.value) {
      void loadMembers(id)
    } else {
      members.value = []
    }
  },
  { immediate: true }
)

watch(selectedPrincipalId, (val) => {
  if (val) {
    manualPrincipalId.value = ''
    lookupResult.value = null
    lookupNotFound.value = false
  }
})

async function handleAddMember() {
  const current = activeWorkspace.value
  if (!current || !canManage.value || !effectiveAddPrincipalId.value) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('添加工作区成员')
    return
  }

  addingMember.value = true
  try {
    await api.upsertWorkspaceMember(current.id, effectiveAddPrincipalId.value, {
      role: newMemberRole.value
    })
    selectedPrincipalId.value = undefined
    manualPrincipalId.value = ''
    lookupQuery.value = ''
    lookupResult.value = null
    lookupNotFound.value = false
    newMemberRole.value = 'Member'
    await Promise.all([loadMembers(current.id), ws.refreshMetadata()])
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

async function handleUpdateMemberRole(member: WorkspaceMemberItem, role: WorkspaceRole) {
  const current = activeWorkspace.value
  if (!current || member.role === role) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('修改成员角色')
    return
  }

  memberBusyId.value = member.principalId
  try {
    await api.upsertWorkspaceMember(current.id, member.principalId, { role })
    await Promise.all([loadMembers(current.id), ws.refreshMetadata()])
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
  const current = activeWorkspace.value
  if (!current) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('移出工作区成员')
    return
  }

  memberBusyId.value = member.principalId
  pendingRemoveId.value = null
  try {
    await api.removeWorkspaceMember(current.id, member.principalId)
    await Promise.all([loadMembers(current.id), ws.refreshMetadata()])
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
</script>

<template>
  <WorkspaceSettingsShell title="成员与角色">
    <div v-if="!ws.meta.value.loaded" class="space-y-4">
      <USkeleton class="h-32 w-full rounded-lg" />
      <USkeleton class="h-56 w-full rounded-lg" />
    </div>

    <div
      v-else-if="!activeWorkspace"
      class="rounded-lg bg-elevated/30 p-8 text-center space-y-3"
    >
      <p class="text-sm font-medium text-default">当前没有可用的工作区</p>
      <UButton size="sm" color="neutral" variant="soft" label="返回工作台" to="/" />
    </div>

    <div
      v-else-if="isGuestWorkspace"
      class="rounded-lg bg-elevated/30 p-8 text-center space-y-3"
    >
      <UIcon name="i-lucide-shield-alert" class="mx-auto size-8 text-muted" />
      <p class="text-sm font-medium text-default">访客无权查看工作区成员列表</p>
      <p class="text-xs text-muted">您当前以访客身份加入此工作区，仅可查看已授权项目内的协作成员。</p>
      <UButton size="sm" color="primary" variant="soft" label="返回工作台" :to="getWorkspacePath(activeWorkspace.id)" />
    </div>

    <template v-else>
      <!-- 添加成员 -->
      <section v-if="canManage" class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div>
          <h2 class="text-sm font-semibold text-default">添加成员</h2>
          <p class="mt-0.5 text-xs text-muted">
            按用户名或邮箱精确查找用户，也可从已知成员中选择或直接输入 Principal ID (UUID)。
          </p>
        </div>

        <div class="space-y-2 rounded-lg bg-elevated/30 p-3">
          <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
            <UInput
              v-model="lookupQuery"
              icon="i-lucide-search"
              placeholder="输入精确用户名或邮箱查找用户"
              autocorrect="off"
              autocapitalize="none"
              spellcheck="false"
              size="sm"
              class="min-w-0 flex-1"
              @keydown.enter.prevent="handleLookupMember"
            />
            <UButton
              size="sm"
              color="neutral"
              variant="soft"
              label="查找"
              :loading="lookupLoading"
              :disabled="!lookupQuery.trim()"
              @click="handleLookupMember"
            />
          </div>
          <p v-if="lookupNotFound" class="text-xs text-error">
            未找到匹配的活跃用户，请确认用户名或邮箱完全一致。
          </p>
          <div v-else-if="lookupResult" class="flex items-center justify-between rounded-md bg-primary/8 px-3 py-2 text-xs">
            <div class="flex items-center gap-2 min-w-0">
              <UIcon name="i-lucide-user-check" class="size-4 shrink-0 text-primary" />
              <span class="font-medium text-default truncate">{{ lookupResult.displayName }}</span>
              <span v-if="lookupResult.username" class="font-mono text-muted truncate">@{{ lookupResult.username }}</span>
            </div>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-x"
              aria-label="清除查找结果"
              @click="lookupResult = null"
            />
          </div>
        </div>

        <form class="space-y-3" @submit.prevent="handleAddMember">
          <div class="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <UFormField v-if="availablePrincipalItems.length > 0" label="或从已知成员/Agent 选择">
              <USelect
                v-model="selectedPrincipalId"
                :items="availablePrincipalItems"
                placeholder="从已知成员选择"
                size="sm"
                class="w-full"
              />
            </UFormField>

            <UFormField :label="availablePrincipalItems.length > 0 ? '或手动输入 Principal ID' : 'Principal ID (UUID)'">
              <UInput
                v-model="manualPrincipalId"
                placeholder="输入 Principal ID (UUID)"
                autocorrect="off"
                autocapitalize="none"
                spellcheck="false"
                size="sm"
                :ui="{ base: 'text-base sm:text-sm font-mono' }"
                class="w-full"
                @focus="selectedPrincipalId = undefined; lookupResult = null"
              />
            </UFormField>
          </div>

          <div class="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <UFormField label="分配角色" class="sm:w-56">
              <USelect
                v-model="newMemberRole"
                :items="assignableRoleItems"
                size="sm"
                class="w-full"
              />
            </UFormField>

            <UButton
              type="submit"
              size="sm"
              color="primary"
              icon="i-lucide-user-plus"
              label="添加成员"
              :loading="addingMember"
              :disabled="!effectiveAddPrincipalId"
              class="justify-center sm:mt-5"
            />
          </div>
        </form>
      </section>

      <!-- 成员列表 -->
      <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div class="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div class="flex items-center gap-2">
            <h2 class="text-sm font-semibold text-default">工作区成员</h2>
            <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums">
              {{ members.length }} 人
            </UBadge>
          </div>

          <search class="w-full sm:w-64">
            <UInput
              v-model="searchQuery"
              icon="i-lucide-search"
              placeholder="搜索姓名、用户名或邮箱"
              size="sm"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </search>
        </div>

        <div v-if="loadingMembers" class="space-y-2">
          <USkeleton class="h-14 w-full rounded-lg" />
          <USkeleton class="h-14 w-full rounded-lg" />
          <USkeleton class="h-14 w-full rounded-lg" />
        </div>

        <div
          v-else-if="filteredMembers.length === 0"
          class="rounded-lg bg-elevated/30 px-4 py-8 text-center text-xs text-muted"
        >
          {{ searchQuery.trim() ? '没有匹配的成员' : '暂无成员记录' }}
        </div>

        <div v-else class="divide-y divide-default/50">
          <div
            v-for="member in filteredMembers"
            :key="member.principalId"
            class="flex flex-col gap-3 px-4 py-3 text-xs sm:flex-row sm:items-center sm:justify-between"
          >
            <div class="min-w-0 space-y-0.5">
              <div class="flex flex-wrap items-center gap-1.5">
                <span class="truncate text-sm font-medium text-default">{{ member.displayName }}</span>
                <UBadge v-if="member.kind === 'Agent'" color="primary" variant="subtle" size="xs" class="shrink-0">
                  Agent
                </UBadge>
                <UBadge v-if="member.principalId === currentPrincipalId" color="neutral" variant="soft" size="xs" class="shrink-0">
                  我
                </UBadge>
              </div>
              <div v-if="member.username || member.email" class="truncate text-xs text-muted">
                {{ member.username ? `@${member.username}` : '' }}{{ member.username && member.email ? ' · ' : '' }}{{ member.email || '' }}
              </div>
            </div>

            <div class="flex shrink-0 flex-wrap items-center gap-2">
              <template v-if="isMemberEditable(member)">
                <USelect
                  :model-value="member.role"
                  :items="assignableRoleItems"
                  size="xs"
                  :disabled="memberBusyId === member.principalId"
                  class="w-40"
                  aria-label="修改成员角色"
                  @update:model-value="(val) => handleUpdateMemberRole(member, val as WorkspaceRole)"
                />

                <template v-if="pendingRemoveId === member.principalId">
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    label="取消"
                    :disabled="memberBusyId === member.principalId"
                    @click="pendingRemoveId = null"
                  />
                  <UButton
                    size="xs"
                    color="error"
                    variant="solid"
                    label="确认移出"
                    :loading="memberBusyId === member.principalId"
                    @click="handleRemoveMember(member)"
                  />
                </template>
                <UButton
                  v-else
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-user-minus"
                  label="移出"
                  class="hover:text-error"
                  :disabled="memberBusyId === member.principalId"
                  @click="pendingRemoveId = member.principalId"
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
      </section>

      <WorkspaceGroupsSection
        v-if="activeWorkspace"
        :workspace-id="activeWorkspace.id"
        :members="members"
        :can-manage="canManage"
      />
    </template>
  </WorkspaceSettingsShell>
</template>
