<script setup lang="ts">
import {
  ACL_ROLE_OPTIONS,
  type AclRole,
  type PrincipalItem,
  type PrincipalLookupItem,
  type WorkspaceGroupItem
} from '~/types/atlas'
import { isOfflineNow } from '~/composables/useOfflineSync'

const props = defineProps<{
  open: boolean
  projectId: string
  projectName: string
  existingPrincipalIds: string[]
  workspacePrincipals: PrincipalItem[]
  workspaceGroups: WorkspaceGroupItem[]
  canAutoAddWorkspaceGuest: boolean
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  granted: []
}>()

const api = useAtlasApi()
const toast = useToast()

const mode = ref<'workspace' | 'external'>('workspace')
const selectedPrincipalId = ref<string | undefined>(undefined)
const role = ref<AclRole>('Member')
const submitting = ref(false)

const externalQuery = ref('')
const lookupLoading = ref(false)
const lookupResult = ref<PrincipalLookupItem | null>(null)
const lookupNotFound = ref(false)

function resetState() {
  mode.value = 'workspace'
  selectedPrincipalId.value = undefined
  role.value = 'Member'
  externalQuery.value = ''
  lookupLoading.value = false
  lookupResult.value = null
  lookupNotFound.value = false
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      resetState()
    }
  }
)

const availableWorkspaceItems = computed(() => {
  const existingSet = new Set(props.existingPrincipalIds)
  const groups = props.workspaceGroups
    .filter(g => !existingSet.has(g.id))
    .map(g => ({
      label: `${g.name}（用户组 · ${g.memberCount} 人）`,
      value: g.id
    }))
  const members = props.workspacePrincipals
    .filter(p => !existingSet.has(p.id))
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
  return [...groups, ...members]
})

const isExternalInWorkspace = computed(() => {
  const match = lookupResult.value
  if (!match) return false
  return props.workspacePrincipals.some(p => p.id === match.principalId)
})

const canSubmit = computed(() => {
  if (submitting.value) return false
  if (mode.value === 'workspace') {
    return Boolean(selectedPrincipalId.value)
  }
  const match = lookupResult.value
  if (!match) return false
  return isExternalInWorkspace.value || props.canAutoAddWorkspaceGuest
})

async function handleLookup() {
  const q = externalQuery.value.trim()
  if (!q || lookupLoading.value) return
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

async function handleSubmit() {
  if (!canSubmit.value) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired(mode.value === 'external' ? '添加外部协作者' : '添加项目授权')
    return
  }

  submitting.value = true
  try {
    if (mode.value === 'workspace' && selectedPrincipalId.value) {
      await api.upsertProjectAcl(props.projectId, {
        principalId: selectedPrincipalId.value,
        role: role.value
      })
      toast.add({ title: '已添加项目授权', color: 'success' })
    } else if (mode.value === 'external' && lookupResult.value) {
      const match = lookupResult.value
      const wasInWorkspace = isExternalInWorkspace.value
      await api.upsertProjectAcl(props.projectId, {
        principalId: match.principalId,
        role: role.value,
        autoAddWorkspaceGuest: true
      })
      toast.add({
        title: !wasInWorkspace
          ? `已将 ${match.displayName} 作为访客加入并授权`
          : `已为 ${match.displayName} 授予项目权限`,
        color: 'success'
      })
    }
    emit('granted')
    emit('update:open', false)
  } catch (err) {
    toast.add({
      title: '授权失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <UModal
    :open="open"
    title="添加授权"
    :description="`为项目「${projectName}」授予访问权限`"
    :ui="{ content: 'sm:max-w-md max-h-[90dvh] overflow-y-auto' }"
    @update:open="(val) => emit('update:open', val)"
  >
    <template #body>
      <div class="space-y-4">
        <div class="grid grid-cols-2 rounded-lg bg-elevated/60 p-1">
          <button
            type="button"
            class="rounded-md px-3 py-1.5 text-xs transition-colors"
            :class="mode === 'workspace' ? 'bg-default text-default shadow-xs' : 'text-muted hover:text-default'"
            @click="mode = 'workspace'"
          >
            工作区成员与组
          </button>
          <button
            type="button"
            class="rounded-md px-3 py-1.5 text-xs transition-colors"
            :class="mode === 'external' ? 'bg-default text-default shadow-xs' : 'text-muted hover:text-default'"
            @click="mode = 'external'"
          >
            外部用户
          </button>
        </div>

        <template v-if="mode === 'workspace'">
          <UFormField label="成员或用户组">
            <USelect
              v-if="availableWorkspaceItems.length > 0"
              v-model="selectedPrincipalId"
              :items="availableWorkspaceItems"
              placeholder="选择用户组、成员或 Agent"
              size="sm"
              class="w-full"
            />
            <div v-else class="rounded-lg bg-elevated/30 px-3 py-2.5 text-xs text-muted">
              当前工作区的成员与用户组均已添加授权
            </div>
          </UFormField>
        </template>

        <template v-else>
          <UFormField label="用户名、邮箱或 Principal ID">
            <form class="flex items-center gap-2" @submit.prevent="handleLookup">
              <UInput
                v-model="externalQuery"
                icon="i-lucide-search"
                placeholder="输入精确用户名（如 @alice）、邮箱或 Principal ID"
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
                :loading="lookupLoading"
                :disabled="!externalQuery.trim()"
                class="shrink-0"
              />
            </form>
          </UFormField>

          <p v-if="lookupNotFound" class="text-xs text-error">
            未找到匹配的活跃用户，请确认用户名、邮箱或 Principal ID 完全一致
          </p>

          <div v-else-if="lookupResult" class="space-y-2 rounded-lg bg-elevated/40 p-3">
            <div class="flex min-w-0 items-center gap-2">
              <UIcon name="i-lucide-user-check" class="size-4 shrink-0 text-primary" />
              <span class="truncate text-sm font-medium text-default">{{ lookupResult.displayName }}</span>
              <span v-if="lookupResult.username" class="truncate font-mono text-xs text-muted">
                @{{ lookupResult.username }}
              </span>
            </div>
            <p v-if="!isExternalInWorkspace && canAutoAddWorkspaceGuest" class="text-xs text-muted">
              该用户尚未加入当前工作区，授权后将自动以访客身份加入，仅可见此项目。
            </p>
            <p v-else-if="!isExternalInWorkspace && !canAutoAddWorkspaceGuest" class="text-xs text-warning">
              该用户尚未加入当前工作区，仅工作区管理员可自动拉入外部访客。
            </p>
          </div>
        </template>

        <UFormField label="授予角色">
          <USelect v-model="role" :items="ACL_ROLE_OPTIONS" size="sm" class="w-full" />
        </UFormField>
      </div>
    </template>

    <template #footer>
      <div class="flex w-full items-center justify-end gap-2">
        <UButton
          size="sm"
          color="neutral"
          variant="ghost"
          label="取消"
          :disabled="submitting"
          @click="emit('update:open', false)"
        />
        <UButton
          size="sm"
          color="primary"
          label="授予权限"
          :loading="submitting"
          :disabled="!canSubmit"
          @click="handleSubmit"
        />
      </div>
    </template>
  </UModal>
</template>
