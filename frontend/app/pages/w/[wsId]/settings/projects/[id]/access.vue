<script setup lang="ts">
import {
  ACL_ROLE_OPTIONS,
  type AclRole,
  type PermissionSchemeItem,
  type ProjectAclItem,
  type ProjectPermissionOverrideItem,
  type WorkspaceGroupItem
} from '~/types/atlas'
import { ATLAS_PERMISSIONS, hasProjectPermission, hasWorkspacePermission } from '~/composables/usePermissions'
import {
  getProjectAccessSettingsPath,
  resolveProjectByParam
} from '~/utils/settingsNav'
import { canManageWorkspaceRole } from '~/utils/workspacePermissions'
import { isOfflineNow } from '~/composables/useOfflineSync'

interface AccessMemberRow {
  key: string
  principalId: string
  displayName: string
  principalType: 'User' | 'Group'
  kind?: 'Human' | 'Agent' | null
  overrideCount: number
  isExplicitAcl: boolean
  aclEntry?: ProjectAclItem
}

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
const grantModalOpen = ref(false)
const drawerOpen = ref(false)
const drawerTarget = ref<{ principalId: string; displayName: string } | null>(null)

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

const existingGrantPrincipalIds = computed(() => {
  const ids = aclEntries.value.map(e => e.principalId)
  if (project.value?.ownerPrincipalId) {
    ids.push(project.value.ownerPrincipalId)
  }
  return ids
})

const diagnoseMemberItems = computed(() =>
  ws.meta.value.principals.map(p => ({
    id: p.id,
    displayName: p.displayName,
    kind: p.kind
  }))
)

const memberRows = computed<AccessMemberRow[]>(() => {
  const rows: AccessMemberRow[] = aclEntries.value.map(entry => ({
    key: `acl:${entry.id}`,
    principalId: entry.principalId,
    displayName: entry.displayName,
    principalType: entry.principalType === 'Group' ? 'Group' : 'User',
    kind: entry.kind,
    overrideCount: entry.principalType === 'Group'
      ? 0
      : (overrideCountByPrincipal.value.get(entry.principalId) ?? 0),
    isExplicitAcl: true,
    aclEntry: entry
  }))

  const explicitUserIds = new Set(
    aclEntries.value.filter(e => e.principalType !== 'Group').map(e => e.principalId)
  )
  const principalById = new Map(ws.meta.value.principals.map(p => [p.id, p]))
  const implicitMap = new Map<string, { displayName: string; count: number }>()

  for (const ov of overrides.value) {
    if (explicitUserIds.has(ov.principalId)) continue
    const existing = implicitMap.get(ov.principalId)
    if (existing) {
      existing.count += 1
    } else {
      implicitMap.set(ov.principalId, {
        displayName: principalById.get(ov.principalId)?.displayName || ov.principalDisplayName,
        count: 1
      })
    }
  }

  for (const [principalId, info] of implicitMap.entries()) {
    const matched = principalById.get(principalId)
    rows.push({
      key: `override:${principalId}`,
      principalId,
      displayName: info.displayName,
      principalType: 'User',
      kind: matched?.kind,
      overrideCount: info.count,
      isExplicitAcl: false
    })
  }

  return rows
})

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

function openDiagnoseDrawer() {
  const current = project.value
  if (!current) return
  const firstMember = aclEntries.value.find(e => e.principalType !== 'Group')
  const candidateId = firstMember?.principalId
    ?? current.ownerPrincipalId
    ?? ws.meta.value.principals[0]?.id
  if (!candidateId) return
  const matched = ws.meta.value.principals.find(p => p.id === candidateId)
  const displayName = firstMember?.displayName ?? matched?.displayName ?? candidateId
  openPermissionDrawer(candidateId, displayName)
}

function handleSwitchDrawerPrincipal(nextId: string) {
  const matched = ws.meta.value.principals.find(p => p.id === nextId)
  drawerTarget.value = {
    principalId: nextId,
    displayName: matched?.displayName ?? nextId
  }
}

async function handleRbacUpdated() {
  const current = project.value
  if (!current) return
  await Promise.all([loadRbacContext(current.id), ws.refreshMetadata({ force: true })])
}

async function handleAccessGranted() {
  const current = project.value
  if (!current) return
  await Promise.all([loadAcl(current.id), ws.refreshMetadata({ force: true })])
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
    void loadAcl(current.id)
  },
  { immediate: true }
)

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
    <template v-if="project">
      <!-- 区块 1：访问策略（可见范围 + 权限方案） -->
      <ProjectPermissionSchemeSection
        :project="project"
        :schemes="schemes"
        :can-edit="canEditProjectScheme"
        @updated="handleRbacUpdated"
      />

      <!-- 区块 2：成员与授权 -->
      <section class="space-y-4">
        <div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
          <div class="min-w-0">
            <h2 class="text-sm font-semibold text-default">成员与授权</h2>
            <p class="mt-0.5 text-xs text-muted">
              管理显式授权成员、用户组及个人权限特例；授权沿子项目向下继承。
            </p>
          </div>

          <div class="flex shrink-0 flex-wrap items-center gap-1.5">
            <UButton
              v-if="activeWorkspaceId && canViewAudit"
              size="sm"
              color="neutral"
              variant="ghost"
              icon="i-lucide-history"
              aria-label="变更记录"
              @click="auditOpen = true"
            >
              <span class="hidden sm:inline">变更记录</span>
            </UButton>
            <UButton
              v-if="diagnoseMemberItems.length > 0"
              size="sm"
              color="neutral"
              variant="ghost"
              icon="i-lucide-scan-search"
              label="权限诊断"
              @click="openDiagnoseDrawer"
            />
            <UButton
              v-if="!aclError && canManageProjectAccess"
              size="sm"
              color="primary"
              variant="soft"
              icon="i-lucide-plus"
              label="添加授权"
              @click="grantModalOpen = true"
            />
          </div>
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
            v-else-if="memberRows.length === 0"
            class="rounded-lg bg-elevated/30 px-4 py-8 text-center text-xs text-muted"
          >
            暂无显式授权成员，点击「添加授权」添加成员、用户组或外部访客。
          </div>

          <div v-else class="divide-y divide-default/50">
            <div
              v-for="row in memberRows"
              :key="row.key"
              class="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:justify-between"
            >
              <button
                v-if="row.principalType !== 'Group'"
                type="button"
                class="flex min-w-0 flex-1 flex-wrap items-center gap-2 rounded-md py-0.5 text-left transition-colors hover:text-primary"
                @click="openPermissionDrawer(row.principalId, row.displayName)"
              >
                <span class="truncate text-sm font-medium text-default">{{ row.displayName }}</span>
                <UBadge v-if="row.kind === 'Agent'" color="primary" variant="subtle" size="xs" class="shrink-0">
                  Agent
                </UBadge>
                <UBadge v-if="!row.isExplicitAcl" color="neutral" variant="soft" size="xs" class="shrink-0">
                  工作区成员
                </UBadge>
                <UBadge
                  v-if="row.overrideCount > 0"
                  color="warning"
                  variant="subtle"
                  size="xs"
                  class="shrink-0 tabular-nums"
                >
                  {{ row.overrideCount }} 项特例
                </UBadge>
              </button>

              <div v-else class="flex min-w-0 flex-1 flex-wrap items-center gap-2 py-0.5">
                <span class="truncate text-sm font-medium text-default">{{ row.displayName }}</span>
                <UBadge color="info" variant="subtle" size="xs" class="shrink-0">
                  用户组
                </UBadge>
              </div>

              <div class="flex shrink-0 items-center justify-end gap-1.5">
                <template v-if="row.isExplicitAcl && row.aclEntry">
                  <USelect
                    :model-value="row.aclEntry.role"
                    :items="ACL_ROLE_OPTIONS"
                    size="xs"
                    class="w-24"
                    :disabled="!canManageProjectAccess || aclBusyPrincipalId === row.principalId"
                    aria-label="修改授权角色"
                    @update:model-value="(val) => handleUpdateAclRole(row.aclEntry!, val as AclRole)"
                  />

                  <UTooltip v-if="row.principalType !== 'Group'" text="细粒度权限">
                    <UButton
                      size="xs"
                      color="neutral"
                      variant="ghost"
                      icon="i-lucide-sliders-horizontal"
                      aria-label="细粒度权限"
                      @click="openPermissionDrawer(row.principalId, row.displayName)"
                    />
                  </UTooltip>

                  <template v-if="canManageProjectAccess && pendingDeleteAclPrincipalId === row.principalId">
                    <UButton
                      size="xs"
                      color="neutral"
                      variant="ghost"
                      label="取消"
                      :disabled="aclBusyPrincipalId === row.principalId"
                      @click="pendingDeleteAclPrincipalId = null"
                    />
                    <UButton
                      size="xs"
                      color="error"
                      variant="solid"
                      label="确认移除"
                      :loading="aclBusyPrincipalId === row.principalId"
                      @click="handleDeleteAcl(row.aclEntry)"
                    />
                  </template>
                  <UTooltip v-else-if="canManageProjectAccess" text="移除授权">
                    <UButton
                      size="xs"
                      color="neutral"
                      variant="ghost"
                      icon="i-lucide-x"
                      aria-label="移除"
                      class="text-muted hover:text-error"
                      :disabled="aclBusyPrincipalId === row.principalId"
                      @click="pendingDeleteAclPrincipalId = row.principalId"
                    />
                  </UTooltip>
                </template>

                <template v-else>
                  <span class="text-xs text-muted">工作区继承</span>
                  <UTooltip text="查看或清除特例">
                    <UButton
                      size="xs"
                      color="neutral"
                      variant="ghost"
                      icon="i-lucide-sliders-horizontal"
                      aria-label="细粒度权限"
                      @click="openPermissionDrawer(row.principalId, row.displayName)"
                    />
                  </UTooltip>
                </template>
              </div>
            </div>
          </div>
        </template>
      </section>

      <ProjectGrantAccessModal
        v-model:open="grantModalOpen"
        :project-id="project.id"
        :project-name="project.name"
        :existing-principal-ids="existingGrantPrincipalIds"
        :workspace-principals="ws.meta.value.principals"
        :workspace-groups="workspaceGroups"
        :can-auto-add-workspace-guest="canAutoAddWorkspaceGuest"
        @granted="handleAccessGranted"
      />

      <ProjectMemberPermissionsDrawer
        v-if="drawerTarget"
        v-model:open="drawerOpen"
        :project-id="project.id"
        :project-name="project.name"
        :principal-id="drawerTarget.principalId"
        :principal-name="drawerTarget.displayName"
        :members="diagnoseMemberItems"
        :can-manage="canManageProjectAccess"
        @update:principal-id="handleSwitchDrawerPrincipal"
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
