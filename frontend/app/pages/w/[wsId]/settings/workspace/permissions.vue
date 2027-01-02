<script setup lang="ts">
import type {
  PermissionCatalog,
  PermissionSchemeItem,
  WorkspaceGroupItem
} from '~/types/atlas'
import { ATLAS_PERMISSIONS, hasWorkspacePermission } from '~/composables/usePermissions'
import { getWorkspacePath } from '~/utils/workspaceRoutes'

useHead({
  title: '权限方案 · 工作区设置 · Noa.Atlas'
})

const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const workspaceId = computed(() => activeWorkspace.value?.id ?? '')
const canView = computed(() =>
  activeWorkspace.value?.myRole !== 'Guest'
  && hasWorkspacePermission(activeWorkspace.value, ATLAS_PERMISSIONS.workspaceSchemesView)
)
const canManage = computed(() =>
  hasWorkspacePermission(activeWorkspace.value, ATLAS_PERMISSIONS.workspaceSchemesManage)
)
const canViewAudit = computed(() =>
  hasWorkspacePermission(activeWorkspace.value, ATLAS_PERMISSIONS.workspaceAuditView)
)

const catalog = ref<PermissionCatalog | null>(null)
const schemes = ref<PermissionSchemeItem[]>([])
const groups = ref<WorkspaceGroupItem[]>([])
const loading = ref(false)
const loadError = ref<string | null>(null)
const selectedId = ref<string | null>(null)

const auditOpen = ref(false)
const createModalOpen = ref(false)
const createSubmitting = ref(false)
const createForm = reactive({ name: '', description: '' })

const selectedScheme = computed(() =>
  schemes.value.find(s => s.id === selectedId.value) ?? schemes.value[0] ?? null
)

const systemSchemes = computed(() => schemes.value.filter(s => s.isSystem))
const customSchemes = computed(() => schemes.value.filter(s => !s.isSystem))

async function loadAll(selectTargetId?: string) {
  const wsId = workspaceId.value
  if (!wsId || !canView.value) return
  loading.value = true
  loadError.value = null
  try {
    const [cat, list, groupList] = await Promise.all([
      catalog.value ? Promise.resolve(catalog.value) : api.getPermissionCatalog(),
      api.listPermissionSchemes(wsId),
      api.listWorkspaceGroups(wsId).catch(() => [] as WorkspaceGroupItem[])
    ])
    catalog.value = cat
    schemes.value = list
    groups.value = groupList
    if (selectTargetId && list.some(s => s.id === selectTargetId)) {
      selectedId.value = selectTargetId
    } else if (!selectedId.value || !list.some(s => s.id === selectedId.value)) {
      selectedId.value = list[0]?.id ?? null
    }
  } catch (err) {
    loadError.value = err instanceof Error ? err.message : '加载权限方案失败'
  } finally {
    loading.value = false
  }
}

watch(
  [workspaceId, canView],
  ([wsId, allowed]) => {
    if (wsId && allowed) void loadAll()
    else {
      schemes.value = []
      groups.value = []
    }
  },
  { immediate: true }
)

async function handleCreateScheme() {
  const name = createForm.name.trim()
  if (!name || !workspaceId.value || createSubmitting.value) return
  createSubmitting.value = true
  try {
    const created = await api.createPermissionScheme(workspaceId.value, {
      name,
      description: createForm.description.trim() || null,
      rules: []
    })
    createModalOpen.value = false
    createForm.name = ''
    createForm.description = ''
    toast.add({ title: `已创建权限方案「${created.name}」`, color: 'success' })
    await loadAll(created.id)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    toast.add({
      title: '创建权限方案失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    createSubmitting.value = false
  }
}

async function handleClone(scheme: PermissionSchemeItem) {
  if (!workspaceId.value) return
  try {
    const cloned = await api.clonePermissionScheme(workspaceId.value, scheme.id, {
      name: `${scheme.name} 副本`
    })
    toast.add({ title: `已复制为「${cloned.name}」`, color: 'success' })
    await loadAll(cloned.id)
  } catch (err) {
    toast.add({
      title: '复制权限方案失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  }
}

async function handleSetDefault(scheme: PermissionSchemeItem) {
  if (!workspaceId.value) return
  try {
    await api.setDefaultPermissionScheme(workspaceId.value, scheme.id)
    toast.add({ title: `已将「${scheme.name}」设为工作区默认方案`, color: 'success' })
    await loadAll(scheme.id)
    await ws.refreshMetadata({ force: true })
  } catch (err) {
    toast.add({
      title: '设置默认方案失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  }
}

async function handleSaved(updated: PermissionSchemeItem) {
  await loadAll(updated.id)
  await ws.refreshMetadata({ force: true })
}

async function handleDeleted() {
  selectedId.value = null
  await loadAll()
  await ws.refreshMetadata({ force: true })
}
</script>

<template>
  <WorkspaceSettingsShell title="权限方案">
    <div v-if="!ws.meta.value.loaded" class="space-y-3">
      <USkeleton v-for="n in 4" :key="n" class="h-12 w-full rounded-lg" />
    </div>

    <div
      v-else-if="!activeWorkspace || !canView"
      class="rounded-lg bg-elevated/30 p-8 text-center space-y-3"
    >
      <UIcon name="i-lucide-shield-alert" class="mx-auto size-8 text-muted" />
      <p class="text-sm font-medium text-default">无权查看工作区权限方案</p>
      <p class="text-xs text-muted">仅工作区正式成员可查看权限方案，所有者或管理员可维护自定义方案。</p>
      <UButton
        v-if="activeWorkspace"
        size="sm"
        color="primary"
        variant="soft"
        label="返回工作台"
        :to="getWorkspacePath(activeWorkspace.id)"
      />
    </div>

    <div v-else class="space-y-4">
      <div class="flex flex-wrap items-center justify-between gap-2">
        <p class="text-xs text-muted">
          管理工作区可复用的权限方案模板，系统预设方案只读，可复制后按需调整。
        </p>
        <div class="flex shrink-0 items-center gap-1.5">
          <UButton
            v-if="canViewAudit"
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-history"
            label="变更记录"
            @click="auditOpen = true"
          />
          <UButton
            v-if="canManage"
            size="sm"
            color="primary"
            variant="soft"
            icon="i-lucide-plus"
            label="新建方案"
            @click="createModalOpen = true"
          />
        </div>
      </div>

      <UAlert
        v-if="!canManage"
        color="neutral"
        variant="subtle"
        icon="i-lucide-lock"
        title="仅工作区所有者或管理员可新建或编辑权限方案；项目可在「共享与授权」中绑定已有方案。"
      />

      <UAlert v-if="loadError" color="error" variant="subtle" icon="i-lucide-alert-circle" :title="loadError" />

      <div class="grid grid-cols-1 gap-6 lg:grid-cols-[260px_minmax(0,1fr)] lg:gap-8 items-start">
        <!-- 左侧方案列表 -->
        <div class="space-y-3 lg:border-r lg:border-default/60 lg:pr-6">
          <div v-if="loading && schemes.length === 0" class="space-y-2">
            <USkeleton v-for="n in 4" :key="n" class="h-10 w-full rounded-lg" />
          </div>

          <template v-else>
            <div class="space-y-1">
              <div class="px-2 text-xs font-medium text-muted">系统内置方案（只读）</div>
              <button
                v-for="s in systemSchemes"
                :key="s.id"
                type="button"
                class="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs transition-colors"
                :class="selectedScheme?.id === s.id ? 'bg-primary/10 text-default font-medium' : 'text-default hover:bg-elevated/60'"
                @click="selectedId = s.id"
              >
                <span class="truncate">{{ s.name }}</span>
                <UBadge v-if="s.isDefaultForWorkspace" color="success" variant="subtle" size="xs" class="shrink-0">
                  默认
                </UBadge>
              </button>
            </div>

            <div class="border-t border-default/60 pt-2.5 space-y-1">
              <div class="px-2 text-xs font-medium text-muted">工作区自定义方案</div>
              <div v-if="customSchemes.length === 0" class="px-2 py-2 text-xs text-muted">
                暂无自定义方案，可新建或复制系统预设。
              </div>
              <button
                v-for="s in customSchemes"
                :key="s.id"
                type="button"
                class="flex w-full items-center justify-between gap-2 rounded-lg px-2.5 py-2 text-left text-xs transition-colors"
                :class="selectedScheme?.id === s.id ? 'bg-primary/10 text-default font-medium' : 'text-default hover:bg-elevated/60'"
                @click="selectedId = s.id"
              >
                <span class="truncate">{{ s.name }}</span>
                <span class="flex shrink-0 items-center gap-1">
                  <UBadge v-if="s.isDefaultForWorkspace" color="success" variant="subtle" size="xs">默认</UBadge>
                  <UBadge v-if="s.boundProjectCount > 0" color="info" variant="subtle" size="xs" class="tabular-nums">
                    {{ s.boundProjectCount }}
                  </UBadge>
                </span>
              </button>
            </div>
          </template>
        </div>

        <!-- 右侧主体优先方案编辑器 -->
        <div class="min-w-0">
          <PermissionSchemeEditor
            v-if="selectedScheme && catalog"
            :workspace-id="workspaceId"
            :scheme="selectedScheme"
            :definitions="catalog.projectPermissions"
            :groups="groups"
            :can-manage="canManage"
            @saved="handleSaved"
            @clone="handleClone"
            @set-default="handleSetDefault"
            @deleted="handleDeleted"
          />
        </div>
      </div>
    </div>

    <AuthzAuditSlideover
      v-if="workspaceId && canViewAudit"
      v-model:open="auditOpen"
      :workspace-id="workspaceId"
    />

    <UModal v-model:open="createModalOpen" title="新建权限方案" :ui="{ content: 'sm:max-w-md' }">
      <template #body>
        <form class="space-y-3.5" @submit.prevent="handleCreateScheme">
          <UFormField label="方案名称" required>
            <UInput v-model="createForm.name" size="sm" placeholder="例如：核心研发方案" class="w-full" />
          </UFormField>
          <UFormField label="说明（可选）">
            <UInput v-model="createForm.description" size="sm" placeholder="简述适用项目场景" class="w-full" />
          </UFormField>
          <div class="flex justify-end gap-2 pt-2">
            <UButton type="button" size="sm" color="neutral" variant="ghost" label="取消" @click="createModalOpen = false" />
            <UButton
              type="submit"
              size="sm"
              color="primary"
              label="创建方案"
              :loading="createSubmitting"
              :disabled="!createForm.name.trim()"
            />
          </div>
        </form>
      </template>
    </UModal>
  </WorkspaceSettingsShell>
</template>
