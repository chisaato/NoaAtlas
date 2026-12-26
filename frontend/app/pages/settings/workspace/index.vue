<script setup lang="ts">
import { WORKSPACE_ROLE_META, type WorkspaceRole } from '~/types/atlas'
import {
  SETTINGS_WORKSPACE_MEMBERS_PATH,
  canDeleteWorkspace,
  canManageWorkspaceRole,
  validateWorkspaceSlug
} from '~/utils/settingsNav'

useHead({
  title: '工作区常规 · 设置 · Noa.Atlas'
})

const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const form = reactive({
  name: '',
  slug: '',
  description: ''
})

const slugError = ref<string | null>(null)
const saving = ref(false)
const confirmDeleteOpen = ref(false)
const deleting = ref(false)

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const myRole = computed<WorkspaceRole>(() => activeWorkspace.value?.myRole ?? 'Guest')
const canManage = computed(() => canManageWorkspaceRole(myRole.value))
const canDelete = computed(() => canDeleteWorkspace(activeWorkspace.value))

const workspaceInitial = computed(() => {
  const raw = activeWorkspace.value?.name?.trim()
  return raw ? Array.from(raw)[0]!.toUpperCase() : 'NA'
})

function syncFormFromWorkspace() {
  const current = activeWorkspace.value
  form.name = current?.name ?? ''
  form.slug = current?.slug ?? ''
  form.description = current?.description ?? ''
  slugError.value = null
  confirmDeleteOpen.value = false
}

watch(
  () => [
    activeWorkspace.value?.id,
    activeWorkspace.value?.name,
    activeWorkspace.value?.slug,
    activeWorkspace.value?.description
  ] as const,
  () => {
    syncFormFromWorkspace()
  },
  { immediate: true }
)

const isDirty = computed(() => {
  const current = activeWorkspace.value
  if (!current) return false
  return form.name.trim() !== current.name
    || form.slug.trim() !== current.slug
    || form.description.trim() !== (current.description ?? '')
})

function handleSlugInput() {
  if (slugError.value) {
    slugError.value = null
  }
}

function handleSlugBlur() {
  slugError.value = validateWorkspaceSlug(form.slug)
}

function resetForm() {
  syncFormFromWorkspace()
}

async function handleSave() {
  const current = activeWorkspace.value
  if (!current || !canManage.value) return
  if (!form.name.trim()) return

  const errMsg = validateWorkspaceSlug(form.slug)
  if (errMsg) {
    slugError.value = errMsg
    return
  }

  saving.value = true
  try {
    await api.updateWorkspace(current.id, {
      name: form.name.trim(),
      slug: form.slug.trim() || undefined,
      description: form.description.trim()
    })
    await ws.refreshMetadata()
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

  deleting.value = true
  try {
    const targetName = current.name
    await api.deleteWorkspace(current.id)
    ws.activeWorkspaceId.value = null
    ws.clearFilter()
    ws.scopeId.value = undefined
    await ws.refreshMetadata()
    toast.add({ title: `已删除工作区「${targetName}」`, color: 'neutral' })
    await router.push('/')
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
      <USkeleton class="h-20 w-full rounded-xl" />
      <USkeleton class="h-56 w-full rounded-xl" />
    </div>

    <div
      v-else-if="!activeWorkspace"
      class="rounded-xl border border-default bg-elevated/30 p-8 text-center space-y-3"
    >
      <p class="text-sm font-medium text-default">当前没有可用的工作区</p>
      <UButton size="sm" color="neutral" variant="soft" label="返回工作台" to="/" />
    </div>

    <template v-else>
      <!-- 工作区概览 -->
      <section class="flex flex-wrap items-center justify-between gap-4 rounded-xl border border-default bg-elevated/30 p-5">
        <div class="flex min-w-0 items-center gap-3">
          <span class="flex size-10 shrink-0 items-center justify-center rounded-lg bg-primary text-sm font-semibold text-white">
            {{ workspaceInitial }}
          </span>
          <div class="min-w-0 space-y-1">
            <div class="flex flex-wrap items-center gap-2">
              <h2 class="truncate text-base font-semibold text-default">{{ activeWorkspace.name }}</h2>
              <UBadge :color="WORKSPACE_ROLE_META[activeWorkspace.myRole].color" variant="soft" size="xs">
                我的角色：{{ WORKSPACE_ROLE_META[activeWorkspace.myRole].label }}
              </UBadge>
              <UBadge v-if="activeWorkspace.isDefault" color="neutral" variant="subtle" size="xs">
                默认工作区
              </UBadge>
            </div>
            <p class="text-xs text-muted">
              {{ activeWorkspace.memberCount }} 位成员 · {{ activeWorkspace.projectCount }} 个项目
            </p>
          </div>
        </div>
        <UButton
          :to="SETTINGS_WORKSPACE_MEMBERS_PATH"
          size="xs"
          color="neutral"
          variant="outline"
          icon="i-lucide-users"
          label="管理成员"
          class="shrink-0 min-h-9"
        />
      </section>

      <!-- 基本信息表单 -->
      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
        <div>
          <h2 class="text-sm font-semibold text-default">基本信息</h2>
          <p class="mt-0.5 text-xs text-muted">
            设置工作区显示名称、URL 标识与简介。
          </p>
        </div>

        <form class="space-y-4" @submit.prevent="handleSave">
          <div class="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <UFormField label="工作区名称" required>
              <UInput
                v-model="form.name"
                placeholder="例如：研发团队 / 个人事务"
                :disabled="!canManage"
                :ui="{ base: 'text-base sm:text-sm' }"
                class="w-full"
              />
            </UFormField>

            <UFormField
              label="Slug（URL 标识）"
              :error="slugError ?? undefined"
              help="仅支持小写字母、数字与连字符，最长 64 位"
            >
              <UInput
                v-model="form.slug"
                placeholder="workspace-slug"
                autocorrect="off"
                autocapitalize="none"
                spellcheck="false"
                :disabled="!canManage"
                :ui="{ base: 'text-base sm:text-sm font-mono' }"
                class="w-full"
                @update:model-value="handleSlugInput"
                @blur="handleSlugBlur"
              />
            </UFormField>
          </div>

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

          <div v-else class="flex flex-wrap items-center justify-end gap-2 border-t border-default pt-4">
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
              :disabled="!isDirty || !form.name.trim() || Boolean(slugError)"
            />
          </div>
        </form>
      </section>

      <!-- 危险区域：Owner 删除非默认工作区 -->
      <section v-if="canDelete" class="rounded-xl border border-default bg-elevated/20 p-5 space-y-3">
        <div>
          <h2 class="text-sm font-semibold text-default">危险操作</h2>
          <p class="mt-0.5 text-xs text-muted">
            删除工作区后，相关成员关系将被移除，此操作不可撤销。
          </p>
        </div>

        <div
          v-if="!confirmDeleteOpen"
          class="flex flex-col gap-3 rounded-lg border border-default bg-default px-4 py-3 sm:flex-row sm:items-center sm:justify-between"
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
