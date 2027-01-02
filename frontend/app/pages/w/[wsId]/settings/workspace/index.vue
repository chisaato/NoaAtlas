<script setup lang="ts">
import { WORKSPACE_ROLE_META, type WorkspaceRole } from '~/types/atlas'
import { getWorkspaceSettingsNavPath } from '~/utils/settingsNav'
import { getWorkspacePath } from '~/utils/workspaceRoutes'
import {
  canDeleteWorkspace,
  canManageWorkspaceRole
} from '~/utils/workspacePermissions'
import {
  clearSettingsDraft,
  readSettingsDraft,
  writeSettingsDraft
} from '~/utils/pagePersistence'

useHead({
  title: '工作区常规 · 设置 · Noa.Atlas'
})

const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const cache = useAtlasCache()
const sync = useOfflineSync()
const toast = useToast()

const form = reactive({
  name: '',
  description: ''
})

const saving = ref(false)
const settingDefault = ref(false)
const confirmDeleteOpen = ref(false)
const deleting = ref(false)

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const myRole = computed<WorkspaceRole>(() => activeWorkspace.value?.myRole ?? 'Guest')
const canManage = computed(() => canManageWorkspaceRole(myRole.value))
const canDelete = computed(() => canDeleteWorkspace(activeWorkspace.value))

const workspaceInitial = computed(() => getDisplayInitial(activeWorkspace.value?.name, 'NA'))

function syncFormFromWorkspace(restoreDraft = false) {
  const current = activeWorkspace.value
  const ns = cache.resolveNamespace(current?.id)
  if (restoreDraft && ns && current) {
    const saved = readSettingsDraft(ns.userId, ns.workspaceId, 'workspace')
    if (saved) {
      form.name = typeof saved.fields.name === 'string' ? saved.fields.name : current.name
      form.description = typeof saved.fields.description === 'string' ? saved.fields.description : (current.description ?? '')
      confirmDeleteOpen.value = false
      return
    }
  }
  form.name = current?.name ?? ''
  form.description = current?.description ?? ''
  confirmDeleteOpen.value = false
}

watch(
  () => [
    activeWorkspace.value?.id,
    activeWorkspace.value?.name,
    activeWorkspace.value?.description
  ] as const,
  () => {
    syncFormFromWorkspace(true)
  },
  { immediate: true }
)

const isDirty = computed(() => {
  const current = activeWorkspace.value
  if (!current) return false
  return form.name.trim() !== current.name
    || form.description.trim() !== (current.description ?? '')
})

watch(
  [() => form.name, () => form.description],
  () => {
    const current = activeWorkspace.value
    const ns = cache.resolveNamespace(current?.id)
    if (!ns || !current) return
    if (isDirty.value) {
      writeSettingsDraft(ns.userId, ns.workspaceId, 'workspace', {
        name: form.name,
        description: form.description
      })
    } else {
      clearSettingsDraft(ns.userId, ns.workspaceId, 'workspace')
    }
  }
)

function resetForm() {
  const current = activeWorkspace.value
  const ns = cache.resolveNamespace(current?.id)
  if (ns) {
    clearSettingsDraft(ns.userId, ns.workspaceId, 'workspace')
  }
  syncFormFromWorkspace(false)
}

async function handleSetDefaultWorkspace() {
  const current = activeWorkspace.value
  if (!current || current.isDefault) return
  if (isOfflineNow()) {
    sync.notifyOnlineRequired('设置默认工作区')
    return
  }

  settingDefault.value = true
  try {
    await api.setDefaultWorkspace(current.id)
    await ws.refreshMetadata({ force: true })
    toast.add({ title: `已将「${current.name}」设为我的默认工作区`, color: 'success' })
  } catch (err) {
    toast.add({
      title: '设置默认工作区失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    settingDefault.value = false
  }
}

async function handleSave() {
  const current = activeWorkspace.value
  if (!current || !canManage.value) return
  if (!form.name.trim()) return
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    sync.notifyOnlineRequired('保存工作区设置')
    return
  }

  saving.value = true
  try {
    await api.updateWorkspace(current.id, {
      name: form.name.trim(),
      description: form.description.trim()
    })
    const ns = cache.resolveNamespace(current.id)
    if (ns) {
      clearSettingsDraft(ns.userId, ns.workspaceId, 'workspace')
    }
    await ws.refreshMetadata({ force: true })
    toast.add({ title: '工作区设置已保存', color: 'success' })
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

async function handleDeleteWorkspace() {
  const current = activeWorkspace.value
  if (!current || !canDelete.value) return
  if (isOfflineNow()) {
    sync.notifyOnlineRequired('删除工作区')
    return
  }

  deleting.value = true
  try {
    const targetName = current.name
    await api.deleteWorkspace(current.id)
    ws.activeWorkspaceId.value = null
    ws.clearFilter()
    ws.scopeId.value = undefined
    await ws.refreshMetadata({ force: true })
    toast.add({ title: `已删除工作区「${targetName}」`, color: 'neutral' })
    const nextWsId = ws.activeWorkspaceId.value
    await router.push(nextWsId ? getWorkspacePath(nextWsId) : '/')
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
  <WorkspaceSettingsShell title="工作区常规">
    <div v-if="!ws.meta.value.loaded" class="space-y-4">
      <USkeleton class="h-20 w-full rounded-lg" />
      <USkeleton class="h-56 w-full rounded-lg" />
    </div>

    <div
      v-else-if="!activeWorkspace"
      class="rounded-lg bg-elevated/30 p-8 text-center space-y-3"
    >
      <p class="text-sm font-medium text-default">当前没有可用的工作区</p>
      <UButton size="sm" color="neutral" variant="soft" label="返回工作台" to="/" />
    </div>

    <template v-else>
      <!-- 工作区概览 -->
      <section class="flex flex-wrap items-center justify-between gap-4 pb-5 border-b border-default/60">
        <div class="flex min-w-0 items-center gap-3">
          <span class="flex size-10 shrink-0 items-center justify-center rounded-lg bg-primary text-sm font-semibold text-inverted">
            {{ workspaceInitial }}
          </span>
          <div class="min-w-0 space-y-1">
            <div class="flex flex-wrap items-center gap-2">
              <h2 class="truncate text-base font-semibold text-default">{{ activeWorkspace.name }}</h2>
              <UBadge :color="WORKSPACE_ROLE_META[activeWorkspace.myRole].color" variant="soft" size="xs">
                我的角色：{{ WORKSPACE_ROLE_META[activeWorkspace.myRole].label }}
              </UBadge>
              <UBadge v-if="activeWorkspace.isDefault" color="primary" variant="subtle" size="xs">
                我的默认
              </UBadge>
            </div>
            <p class="text-xs text-muted">
              {{ activeWorkspace.memberCount }} 位成员 · {{ activeWorkspace.projectCount }} 个项目
            </p>
            <p class="text-xs font-mono text-muted break-all">
              ID: {{ activeWorkspace.id }}
            </p>
          </div>
        </div>
        <div class="flex flex-wrap items-center gap-2 shrink-0">
          <UButton
            v-if="!activeWorkspace.isDefault"
            size="xs"
            color="primary"
            variant="soft"
            icon="i-lucide-star"
            label="设为我的默认工作区"
            :loading="settingDefault"
            class="min-h-9"
            @click="handleSetDefaultWorkspace"
          />
          <UButton
            :to="getWorkspaceSettingsNavPath(activeWorkspace?.id, 'members')"
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-users"
            label="管理成员"
            class="min-h-9"
          />
        </div>
      </section>

      <!-- 基本信息表单 -->
      <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div>
          <h2 class="text-sm font-semibold text-default">基本信息</h2>
          <p class="mt-0.5 text-xs text-muted">
            设置工作区显示名称与简介。名称仅作展示用途，允许重名。
          </p>
        </div>

        <form class="space-y-4" @submit.prevent="handleSave">
          <UFormField label="工作区名称" required>
            <UInput
              v-model="form.name"
              placeholder="例如：研发团队 / 个人事务"
              :disabled="!canManage"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </UFormField>

          <UFormField label="描述">
            <UTextarea
              v-model="form.description"
              :rows="3"
              placeholder="可选说明..."
              :disabled="!canManage"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </UFormField>

          <p v-if="!canManage" class="text-xs text-muted">
            当前角色仅支持查看工作区信息，如需修改请联系工作区管理员或所有者。
          </p>

          <div v-else class="flex flex-wrap items-center justify-end gap-2 border-t border-default/60 pt-4">
            <UButton
              v-if="isDirty"
              color="neutral"
              variant="ghost"
              size="sm"
              label="重置"
              :disabled="saving"
              @click="resetForm"
            />
            <UButton
              type="submit"
              color="primary"
              size="sm"
              label="保存更改"
              :loading="saving"
              :disabled="!isDirty || !form.name.trim()"
            />
          </div>
        </form>
      </section>

      <!-- 危险区域：Owner 删除非默认工作区 -->
      <section v-if="canDelete" class="space-y-3 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div>
          <h2 class="text-sm font-semibold text-default">危险操作</h2>
          <p class="mt-0.5 text-xs text-muted">
            删除工作区后，相关成员关系将被移除，此操作不可撤销。
          </p>
        </div>

        <div
          v-if="!confirmDeleteOpen"
          class="flex flex-col gap-3 rounded-lg bg-elevated/30 px-4 py-3 sm:flex-row sm:items-center sm:justify-between"
        >
          <div class="text-xs text-muted">
            仅工作区所有者可删除非默认工作区。
          </div>
          <UButton
            size="sm"
            color="neutral"
            variant="outline"
            icon="i-lucide-trash-2"
            label="删除工作区"
            class="shrink-0 justify-center hover:border-error/60 hover:text-error"
            @click="confirmDeleteOpen = true"
          />
        </div>

        <div
          v-else
          class="flex flex-col gap-3 rounded-lg border border-error/50 bg-error/10 px-4 py-3 sm:flex-row sm:items-center sm:justify-between"
        >
          <div class="text-xs font-medium text-error break-words">
            确认删除工作区「{{ activeWorkspace.name }}」？
          </div>
          <div class="flex shrink-0 items-center justify-end gap-2">
            <UButton
              size="sm"
              color="neutral"
              variant="ghost"
              label="取消"
              :disabled="deleting"
              @click="confirmDeleteOpen = false"
            />
            <UButton
              size="sm"
              color="error"
              variant="solid"
              label="确认删除"
              :loading="deleting"
              @click="handleDeleteWorkspace"
            />
          </div>
        </div>
      </section>
    </template>
  </WorkspaceSettingsShell>
</template>
