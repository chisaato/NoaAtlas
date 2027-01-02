<script setup lang="ts">
import {
  PROJECT_VISIBILITY_META,
  type AclRole,
  type PermissionSchemeItem,
  type PrincipalLookupItem,
  type ProjectAclItem,
  type ProjectPermissionOverrideItem,
  type WorkspaceGroupItem
} from '~/types/atlas'
import { ATLAS_PERMISSIONS, hasProjectPermission, hasWorkspacePermission } from '~/composables/usePermissions'
import {
  getProjectAccessSettingsPath,
  getProjectSettingsPath,
  resolveProjectByParam
} from '~/utils/settingsNav'
import { canManageWorkspaceRole } from '~/utils/workspacePermissions'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const routeParam = computed(() => String(route.params.id ?? ''))
const project = computed(() => resolveProjectByParam(ws.meta.value.projects, routeParam.value))

useHead({
  title: () => (project.value ? `共享与授权 · ${project.value.name} · Noa.Atlas` : '共享与授权 · Noa.Atlas')
})

const aclEntries = ref<ProjectAclItem[]>([])
const loadingAcl = ref(false)
const aclError = ref<string | null>(null)
const aclBusyPrincipalId = ref<string | null>(null)
const pendingDeleteAclPrincipalId = ref<string | null>(null)

const schemes = ref<PermissionSchemeItem[]>([])
const workspaceGroups = ref<WorkspaceGroupItem[]>([])
const overrides = ref<ProjectPermissionOverrideItem[]>([])

const auditOpen = ref(false)
const drawerOpen = ref(false)
const drawerTarget = ref<{ principalId: string; displayName: string } | null>(null)
const diagnoseMemberId = ref<string | undefined>(undefined)

const aclPrincipalId = ref<string | undefined>(undefined)
const aclRole = ref<AclRole>('Member')
const addingAcl = ref(false)

const externalLookupQuery = ref('')
const externalLookupLoading = ref(false)
const externalLookupResult = ref<PrincipalLookupItem | null>(null)
const externalLookupNotFound = ref(false)
const externalAclRole = ref<AclRole>('Member')
const addingExternalAcl = ref(false)

const activeWorkspaceId = computed(() => ws.activeWorkspace.value?.id ?? '')
const canAutoAddWorkspaceGuest = computed(() =>
  canManageWorkspaceRole(ws.activeWorkspace.value?.myRole ?? 'Guest')
)
const canEditProjectScheme = computed(() =>
  hasProjectPermission(project.value, ATLAS_PERMISSIONS.projectEdit)
)
const canManageProjectAccess = computed(() =>
  hasProjectPermission(project.value, ATLAS_PERMISSIONS.projectAccessManage)
)
const canViewAudit = computed(() =>
  hasWorkspacePermission(ws.activeWorkspace.value, ATLAS_PERMISSIONS.workspaceAuditView)
)

const overrideCountByPrincipal = computed(() => {
  const map = new Map<string, number>()
  for (const ov of overrides.value) {
    map.set(ov.principalId, (map.get(ov.principalId) ?? 0) + 1)
  }
  return map
})

const isExternalLookupInWorkspace = computed(() => {
  const match = externalLookupResult.value
  if (!match) return false
  return ws.meta.value.principals.some(p => p.id === match.principalId)
})

const visibilityMeta = PROJECT_VISIBILITY_META

async function loadRbacContext(projectId: string) {
  const wsId = activeWorkspaceId.value
  const [schemeList, groupList, overrideList] = await Promise.all([
    wsId ? api.listPermissionSchemes(wsId).catch(() => [] as PermissionSchemeItem[]) : Promise.resolve([]),
    wsId ? api.listWorkspaceGroups(wsId).catch(() => [] as WorkspaceGroupItem[]) : Promise.resolve([]),
    api.listProjectPermissionOverrides(projectId).catch(() => [] as ProjectPermissionOverrideItem[])
  ])
  schemes.value = schemeList
  workspaceGroups.value = groupList
  overrides.value = overrideList
}

async function loadAcl(projectId: string) {
  loadingAcl.value = true
  aclError.value = null
  pendingDeleteAclPrincipalId.value = null
  try {
    aclEntries.value = await api.listProjectAcl(projectId)
    await loadRbacContext(projectId)
  } catch (err) {
    aclEntries.value = []
    aclError.value = err instanceof Error ? err.message : '读取项目授权失败'
  } finally {
    loadingAcl.value = false
  }
}

function openPermissionDrawer(principalId: string, displayName: string) {
  drawerTarget.value = { principalId, displayName }
  drawerOpen.value = true
}

function openDiagnoseSelectedMember() {
  const pid = diagnoseMemberId.value
  if (!pid) return
  const found = ws.meta.value.principals.find(p => p.id === pid)
  openPermissionDrawer(pid, found?.displayName ?? pid)
}

async function handleRbacUpdated() {
  const current = project.value
  if (!current) return
  await Promise.all([loadRbacContext(current.id), ws.refreshMetadata({ force: true })])
}

watch(
  [project, routeParam],
  ([current, raw]) => {
    if (!current) {
      aclEntries.value = []
      aclError.value = null
      return
    }
    if (raw && raw.toLowerCase() !== current.id.toLowerCase()) {
      void router.replace(getProjectAccessSettingsPath(current.id, ws.activeWorkspaceId.value))
      return
    }
    aclPrincipalId.value = undefined
    aclRole.value = 'Member'
    externalLookupQuery.value = ''
    externalLookupResult.value = null
    externalLookupNotFound.value = false
    externalAclRole.value = 'Member'
    void loadAcl(current.id)
  },
  { immediate: true }
)

const availablePrincipalItems = computed(() => {
  const current = project.value
  if (!current) return []
  const existingIds = new Set(aclEntries.value.map(e => e.principalId))
  existingIds.add(current.ownerPrincipalId)
  const members = ws.meta.value.principals
    .filter(p => !existingIds.has(p.id))
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
  const groups = workspaceGroups.value
    .filter(g => !existingIds.has(g.id))
    .map(g => ({
      label: `${g.name}（用户组 · ${g.memberCount} 人）`,
      value: g.id
    }))
  return [...groups, ...members]
})

const diagnoseMemberItems = computed(() =>
  ws.meta.value.principals.map(p => ({
    label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
    value: p.id
  }))
)

const roleItems: Array<{ label: string; value: AclRole }> = [
  { label: '只读 (Viewer)', value: 'Viewer' },
  { label: '协作 (Member)', value: 'Member' },
  { label: '管理 (Admin)', value: 'Admin' }
]

async function handleAddAcl() {
  const current = project.value
  if (!current || !aclPrincipalId.value) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('添加项目授权')
    return
  }

  addingAcl.value = true
  try {
    await api.upsertProjectAcl(current.id, {
      principalId: aclPrincipalId.value,
      role: aclRole.value
    })
    aclPrincipalId.value = undefined
    aclRole.value = 'Member'
    await Promise.all([loadAcl(current.id), ws.refreshMetadata()])
    toast.add({ title: '已添加项目授权', color: 'success' })
  } catch (err) {
    toast.add({
      title: '授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    addingAcl.value = false
  }
}

async function handleLookupExternal() {
  const q = externalLookupQuery.value.trim()
  if (!q) return
  externalLookupLoading.value = true
  externalLookupNotFound.value = false
  externalLookupResult.value = null
  try {
    const found = await api.lookupPrincipal(q)
    if (!found) {
      externalLookupNotFound.value = true
      return
    }
    externalLookupResult.value = found
  } catch (err) {
    toast.add({
      title: '查找用户失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    externalLookupLoading.value = false
  }
}

async function handleAddExternalAcl() {
  const current = project.value
  const match = externalLookupResult.value
  if (!current || !match) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('添加外部协作者')
    return
  }

  const wasInWorkspace = isExternalLookupInWorkspace.value
  addingExternalAcl.value = true
  try {
    await api.upsertProjectAcl(current.id, {
      principalId: match.principalId,
      role: externalAclRole.value,
      autoAddWorkspaceGuest: true
    })
    externalLookupQuery.value = ''
    externalLookupResult.value = null
    externalLookupNotFound.value = false
    externalAclRole.value = 'Member'
    await Promise.all([loadAcl(current.id), ws.refreshMetadata({ force: true })])
    toast.add({
      title: !wasInWorkspace
        ? `已将 ${match.displayName} 作为访客加入工作区并授予项目权限`
        : `已为 ${match.displayName} 授予项目权限`,
      color: 'success'
    })
  } catch (err) {
    toast.add({
      title: '授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    addingExternalAcl.value = false
  }
}

async function handleUpdateAclRole(entry: ProjectAclItem, role: AclRole) {
  const current = project.value
  if (!current || entry.role === role) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('修改项目授权角色')
    return
  }

  aclBusyPrincipalId.value = entry.principalId
  try {
    await api.upsertProjectAcl(current.id, {
      principalId: entry.principalId,
      role
    })
    await Promise.all([loadAcl(current.id), ws.refreshMetadata()])
    toast.add({ title: `已更新 ${entry.displayName} 的授权角色`, color: 'success' })
  } catch (err) {
    toast.add({
      title: '修改授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    aclBusyPrincipalId.value = null
  }
}

async function handleDeleteAcl(entry: ProjectAclItem) {
  const current = project.value
  if (!current) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('移除项目授权')
    return
  }

  aclBusyPrincipalId.value = entry.principalId
  pendingDeleteAclPrincipalId.value = null
  try {
    await api.deleteProjectAcl(current.id, entry.principalId)
    await Promise.all([loadAcl(current.id), ws.refreshMetadata()])
    toast.add({ title: `已移除 ${entry.displayName} 的授权`, color: 'neutral' })
  } catch (err) {
    toast.add({
      title: '移除授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    aclBusyPrincipalId.value = null
  }
}
</script>

<template>
  <ProjectSettingsShell :project="project" title="共享与授权">
    <template v-if="project && activeWorkspaceId && canViewAudit" #actions>
      <UButton
        size="xs"
        color="neutral"
        variant="outline"
        icon="i-lucide-history"
        label="项目授权审计"
        @click="auditOpen = true"
      />
    </template>

    <template v-if="project">
      <!-- 项目权限方案绑定 -->
      <ProjectPermissionSchemeSection
        :project="project"
        :schemes="schemes"
        :can-edit="canEditProjectScheme"
        @updated="handleRbacUpdated"
      />

      <!-- 当前可见范围摘要 -->
      <section class="flex flex-col gap-3 pb-5 border-b border-default/60 sm:flex-row sm:items-center sm:justify-between">
        <div class="min-w-0 space-y-1">
          <div class="flex flex-wrap items-center gap-2">
            <span class="text-sm font-semibold text-default">可见范围</span>
            <UBadge :color="visibilityMeta[project.visibility].color" variant="subtle" size="xs">
              {{ visibilityMeta[project.visibility].label }}
            </UBadge>
          </div>
          <p class="text-xs text-muted">
            {{ visibilityMeta[project.visibility].desc }}
          </p>
        </div>
        <UButton
          size="xs"
          color="neutral"
          variant="outline"
          label="修改可见范围"
          :to="getProjectSettingsPath(project.id, ws.activeWorkspaceId.value)"
          class="shrink-0 justify-center"
        />
      </section>

      <!-- 子树 ACL 授权管理 -->
      <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div>
          <h2 class="text-sm font-semibold text-default">项目及子项目共享授权 (ACL)</h2>
          <p class="mt-0.5 text-xs text-muted">
            授权沿项目子树向下继承；为「仅自己可见」项目添加授权时会自动切换为「按授权树共享」。
          </p>
        </div>

        <div v-if="aclError" class="rounded-lg bg-elevated/30 px-4 py-3 text-xs text-muted">
          无法读取当前项目的授权列表：{{ aclError }}
        </div>

        <template v-else>
          <div v-if="loadingAcl" class="space-y-2">
            <USkeleton class="h-12 w-full rounded-lg" />
            <USkeleton class="h-12 w-full rounded-lg" />
          </div>

          <div
            v-else-if="aclEntries.length === 0"
            class="rounded-lg bg-elevated/30 px-4 py-6 text-center text-xs text-muted"
          >
            暂无显式授权成员
          </div>

          <div v-else class="divide-y divide-default/50">
            <div
              v-for="entry in aclEntries"
              :key="entry.id"
              class="flex flex-col gap-2.5 px-4 py-3 text-xs sm:flex-row sm:items-center sm:justify-between"
            >
              <div class="flex min-w-0 flex-wrap items-center gap-1.5">
                <span class="truncate text-sm font-medium text-default">{{ entry.displayName }}</span>
                <UBadge v-if="entry.principalType === 'Group'" color="info" variant="subtle" size="xs" class="shrink-0">
                  用户组
                </UBadge>
                <UBadge v-else-if="entry.kind === 'Agent'" color="primary" variant="subtle" size="xs" class="shrink-0">
                  Agent
                </UBadge>
                <UBadge
                  v-if="entry.principalType !== 'Group' && (overrideCountByPrincipal.get(entry.principalId) ?? 0) > 0"
                  color="warning"
                  variant="subtle"
                  size="xs"
                  class="shrink-0 tabular-nums"
                >
                  {{ overrideCountByPrincipal.get(entry.principalId) }} 项特例
                </UBadge>
              </div>

              <div class="flex shrink-0 flex-wrap items-center gap-2">
                <UButton
                  v-if="entry.principalType !== 'Group'"
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-sliders-horizontal"
                  label="细粒度权限"
                  @click="openPermissionDrawer(entry.principalId, entry.displayName)"
                />
                <USelect
                  :model-value="entry.role"
                  :items="roleItems"
                  size="xs"
                  class="w-36"
                  :disabled="aclBusyPrincipalId === entry.principalId"
                  aria-label="修改授权角色"
                  @update:model-value="(val) => handleUpdateAclRole(entry, val as AclRole)"
                />

                <template v-if="pendingDeleteAclPrincipalId === entry.principalId">
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    label="取消"
                    :disabled="aclBusyPrincipalId === entry.principalId"
                    @click="pendingDeleteAclPrincipalId = null"
                  />
                  <UButton
                    size="xs"
                    color="error"
                    variant="solid"
                    label="确认移除"
                    :loading="aclBusyPrincipalId === entry.principalId"
                    @click="handleDeleteAcl(entry)"
                  />
                </template>
                <UButton
                  v-else
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-x"
                  label="移除"
                  class="hover:text-error"
                  :disabled="aclBusyPrincipalId === entry.principalId"
                  @click="pendingDeleteAclPrincipalId = entry.principalId"
                />
              </div>
            </div>
          </div>

          <form class="flex flex-col gap-2.5 border-t border-default/60 pt-4 sm:flex-row sm:items-center" @submit.prevent="handleAddAcl">
            <USelect
              v-model="aclPrincipalId"
              :items="availablePrincipalItems"
              placeholder="选择用户组、工作区内成员或 Agent"
              size="sm"
              class="w-full sm:flex-1"
            />
            <div class="flex items-center gap-2 sm:shrink-0">
              <USelect v-model="aclRole" :items="roleItems" size="sm" class="flex-1 sm:w-36 sm:flex-none" />
              <UButton
                type="submit"
                size="sm"
                color="primary"
                variant="soft"
                label="添加授权"
                :loading="addingAcl"
                :disabled="!aclPrincipalId"
                class="shrink-0"
              />
            </div>
          </form>

          <!-- 诊断 / 设置任意工作区成员个人特例 -->
          <div class="space-y-2 border-t border-default/60 pt-4">
            <div>
              <h3 class="text-xs font-semibold text-default">诊断 / 设置任意工作区成员个人特例</h3>
              <p class="mt-0.5 text-xs text-muted">
                对「工作区成员可见」项目的非显式 ACL 成员，也可在此查看权限来源链路或配置个人覆盖。
              </p>
            </div>
            <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
              <USelect
                v-model="diagnoseMemberId"
                :items="diagnoseMemberItems"
                placeholder="选择工作区成员或 Agent"
                size="sm"
                class="w-full sm:max-w-sm"
              />
              <UButton
                size="sm"
                color="neutral"
                variant="soft"
                icon="i-lucide-scan-search"
                label="查看 / 覆盖"
                :disabled="!diagnoseMemberId"
                class="shrink-0 justify-center"
                @click="openDiagnoseSelectedMember"
              />
            </div>
          </div>

          <!-- 精确查找并一步拉入外部协作者 -->
          <div class="space-y-3 border-t border-default/60 pt-4">
            <div>
              <h3 class="text-xs font-semibold text-default">按用户名或邮箱添加外部协作者</h3>
              <p class="mt-0.5 text-xs text-muted">
                精确匹配全站活跃用户（不会列出他人工作区成员）。若对方尚未加入当前工作区，授权后将自动以访客 (Guest) 身份加入，仅可见此项目。
              </p>
            </div>

            <form class="flex flex-col gap-2 sm:flex-row sm:items-center" @submit.prevent="handleLookupExternal">
              <UInput
                v-model="externalLookupQuery"
                icon="i-lucide-search"
                placeholder="输入精确用户名或邮箱（如 alice 或 alice@example.com）"
                autocorrect="off"
                autocapitalize="none"
                spellcheck="false"
                size="sm"
                class="min-w-0 flex-1"
              />
              <UButton
                type="submit"
                size="sm"
                color="neutral"
                variant="soft"
                label="查找"
                :loading="externalLookupLoading"
                :disabled="!externalLookupQuery.trim()"
                class="shrink-0"
              />
            </form>

            <p v-if="externalLookupNotFound" class="text-xs text-error">
              未找到匹配的活跃用户，请确认用户名或邮箱完全一致
            </p>

            <div
              v-else-if="externalLookupResult"
              class="space-y-2.5 rounded-lg bg-elevated/30 p-3"
            >
              <div class="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                <div class="flex items-center gap-2 min-w-0">
                  <UIcon name="i-lucide-user-check" class="size-4 shrink-0 text-primary" />
                  <span class="text-sm font-medium text-default truncate">{{ externalLookupResult.displayName }}</span>
                  <span v-if="externalLookupResult.username" class="font-mono text-xs text-muted truncate">
                    @{{ externalLookupResult.username }}
                  </span>
                </div>
                <div class="flex items-center gap-2 shrink-0">
                  <USelect v-model="externalAclRole" :items="roleItems" size="xs" class="w-36" />
                  <UButton
                    size="xs"
                    color="primary"
                    label="授予访问权限"
                    :loading="addingExternalAcl"
                    :disabled="!isExternalLookupInWorkspace && !canAutoAddWorkspaceGuest"
                    @click="handleAddExternalAcl"
                  />
                </div>
              </div>

              <p
                v-if="!isExternalLookupInWorkspace && canAutoAddWorkspaceGuest"
                class="text-xs text-muted"
              >
                该用户尚未加入当前工作区，授权后将自动以访客 (Guest) 身份加入，仅可见此项目。
              </p>
              <p
                v-else-if="!isExternalLookupInWorkspace && !canAutoAddWorkspaceGuest"
                class="text-xs text-warning"
              >
                该用户尚未加入当前工作区；仅工作区管理员 (Admin/Owner) 可自动拉入外部访客。
              </p>
            </div>
          </div>
        </template>
      </section>

      <ProjectMemberPermissionsDrawer
        v-if="drawerTarget"
        v-model:open="drawerOpen"
        :project-id="project.id"
        :project-name="project.name"
        :principal-id="drawerTarget.principalId"
        :principal-name="drawerTarget.displayName"
        :can-manage="canManageProjectAccess"
        @updated="handleRbacUpdated"
      />

      <AuthzAuditSlideover
        v-if="activeWorkspaceId && canViewAudit"
        v-model:open="auditOpen"
        :workspace-id="activeWorkspaceId"
        :project-id="project.id"
      />
    </template>
  </ProjectSettingsShell>
</template>
