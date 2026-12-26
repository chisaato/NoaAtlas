<script setup lang="ts">
import type { AclRole, ProjectAclItem, ProjectVisibility } from '~/types/atlas'
import {
  getProjectAccessSettingsPath,
  getProjectSettingsPath,
  resolveProjectByParam
} from '~/utils/settingsNav'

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

const aclPrincipalId = ref<string | undefined>(undefined)
const aclRole = ref<AclRole>('Member')
const addingAcl = ref(false)

const visibilityMeta: Record<ProjectVisibility, { label: string; desc: string; color: 'neutral' | 'info' | 'primary' }> = {
  Private: {
    label: '仅自己可见 (Private)',
    desc: '仅项目所有者与显式授权成员可访问；添加 ACL 授权后会自动切换为「按授权树共享」。',
    color: 'neutral'
  },
  Shared: {
    label: '按授权树共享 (Shared)',
    desc: '项目所有者与命中授权树的成员可访问，授权会沿子项目向下继承。',
    color: 'info'
  },
  Workspace: {
    label: '工作区成员可见 (Workspace)',
    desc: '当前工作区内的所有成员均可浏览此项目。',
    color: 'primary'
  }
}

async function loadAcl(projectId: string) {
  loadingAcl.value = true
  aclError.value = null
  pendingDeleteAclPrincipalId.value = null
  try {
    aclEntries.value = await api.listProjectAcl(projectId)
  } catch (err) {
    aclEntries.value = []
    aclError.value = err instanceof Error ? err.message : '读取项目授权失败'
  } finally {
    loadingAcl.value = false
  }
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
      void router.replace(getProjectAccessSettingsPath(current.id))
      return
    }
    aclPrincipalId.value = undefined
    aclRole.value = 'Member'
    void loadAcl(current.id)
  },
  { immediate: true }
)

const availablePrincipalItems = computed(() => {
  const current = project.value
  if (!current) return []
  const existingIds = new Set(aclEntries.value.map(e => e.principalId))
  existingIds.add(current.ownerPrincipalId)
  return ws.meta.value.principals
    .filter(p => !existingIds.has(p.id))
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
})

const roleItems: Array<{ label: string; value: AclRole }> = [
  { label: '只读 (Viewer)', value: 'Viewer' },
  { label: '协作 (Member)', value: 'Member' },
  { label: '管理 (Admin)', value: 'Admin' }
]

async function handleAddAcl() {
  const current = project.value
  if (!current || !aclPrincipalId.value) return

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

async function handleUpdateAclRole(entry: ProjectAclItem, role: AclRole) {
  const current = project.value
  if (!current || entry.role === role) return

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
      <!-- 当前可见范围摘要 -->
      <section class="flex flex-col gap-3 rounded-xl border border-default bg-elevated/30 p-5 sm:flex-row sm:items-center sm:justify-between">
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
          :to="getProjectSettingsPath(project.id)"
          class="shrink-0 justify-center"
        />
      </section>

      <!-- 子树 ACL 授权管理 -->
      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
        <div>
          <h2 class="text-sm font-semibold text-default">项目及子项目共享授权 (ACL)</h2>
          <p class="mt-0.5 text-xs text-muted">
            授权沿项目子树向下继承；为「仅自己可见」项目添加授权时会自动切换为「按授权树共享」。
          </p>
        </div>

        <div v-if="aclError" class="rounded-lg border border-default bg-default px-4 py-3 text-xs text-muted">
          无法读取当前项目的授权列表：{{ aclError }}
        </div>

        <template v-else>
          <div v-if="loadingAcl" class="space-y-2">
            <USkeleton class="h-12 w-full rounded-lg" />
            <USkeleton class="h-12 w-full rounded-lg" />
          </div>

          <div
            v-else-if="aclEntries.length === 0"
            class="rounded-lg border border-default bg-default px-4 py-6 text-center text-xs text-muted"
          >
            暂无显式授权成员
          </div>

          <div v-else class="divide-y divide-default rounded-lg border border-default bg-default">
            <div
              v-for="entry in aclEntries"
              :key="entry.id"
              class="flex flex-col gap-2.5 px-4 py-3 text-xs sm:flex-row sm:items-center sm:justify-between"
            >
              <div class="flex min-w-0 items-center gap-2">
                <span class="truncate text-sm font-medium text-default">{{ entry.displayName }}</span>
                <UBadge v-if="entry.kind === 'Agent'" color="primary" variant="subtle" size="xs" class="shrink-0">
                  Agent
                </UBadge>
              </div>

              <div class="flex shrink-0 flex-wrap items-center gap-2">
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

          <form class="flex flex-col gap-2.5 border-t border-default pt-4 sm:flex-row sm:items-center" @submit.prevent="handleAddAcl">
            <USelect
              v-model="aclPrincipalId"
              :items="availablePrincipalItems"
              placeholder="选择成员或 Agent"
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
        </template>
      </section>
    </template>
  </ProjectSettingsShell>
</template>
