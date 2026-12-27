<script setup lang="ts">
import { handleAuthPageError } from '~/utils/authError'
import type { AdminProviderPolicy, AdminSettingsResponse, WorkspaceOnboardingMode } from '~/types/atlas'

type ProviderCreateUserOverride = 'inherit' | 'allow' | 'deny'

useHead({
  title: '认证与注册策略 · 超管后台 · Noa.Atlas'
})

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const sync = useOfflineSync()
const toast = useToast()

const loading = ref(false)
const settings = ref<AdminSettingsResponse | null>(null)
const savingSettings = ref(false)

const providerDraft = reactive<Record<string, { allowCreateUserOverride: ProviderCreateUserOverride; allowedGroupsText: string; requireInvite: boolean }>>({})

const onboardingModeItems: Array<{ label: string; value: WorkspaceOnboardingMode }> = [
  { label: '加入共享默认工作区（单团队自托管）', value: 'SharedDefaultWorkspace' },
  { label: '为每位新用户创建独立个人工作区（多租户共享）', value: 'PersonalWorkspacePerUser' }
]

const sharedWorkspaceItems = computed(() =>
  (settings.value?.availableWorkspaces ?? []).map(w => ({
    label: `${w.name}（${w.memberCount} 位成员）`,
    value: w.id
  }))
)

const defaultSharedWorkspaceIdModel = computed<string | undefined>({
  get: () => settings.value?.defaultSharedWorkspaceId ?? undefined,
  set: (value) => {
    if (settings.value) {
      settings.value.defaultSharedWorkspaceId = value ?? null
    }
  }
})

function syncDrafts(s: AdminSettingsResponse) {
  for (const p of s.configuredProviders) {
    const existing = s.providerPolicies[p.key]
    providerDraft[p.key] = {
      allowCreateUserOverride:
        existing?.allowCreateUserOverride === true
          ? 'allow'
          : existing?.allowCreateUserOverride === false
            ? 'deny'
            : 'inherit',
      allowedGroupsText: (existing?.allowedGroups ?? []).join(', '),
      requireInvite: Boolean(existing?.requireInvite)
    }
  }
}

async function loadSettings() {
  if (!ws.meta.value.me?.isInstanceAdmin) return
  loading.value = true
  try {
    const s = await api.getAdminSettings()
    settings.value = s
    syncDrafts(s)
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    toast.add({ title: '加载策略失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

useOnInstanceAdminReady(() => {
  void loadSettings()
})

async function handleSaveSettings() {
  if (!settings.value) return
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    sync.notifyOnlineRequired('保存实例策略')
    return
  }
  savingSettings.value = true
  try {
    const policies: Record<string, AdminProviderPolicy> = {}
    for (const [key, draft] of Object.entries(providerDraft)) {
      policies[key] = {
        allowCreateUserOverride:
          draft.allowCreateUserOverride === 'allow'
            ? true
            : draft.allowCreateUserOverride === 'deny'
              ? false
              : null,
        allowedGroups: draft.allowedGroupsText
          .split(',')
          .map(s => s.trim())
          .filter(Boolean),
        requireInvite: draft.requireInvite
      }
    }

    const updated = await api.updateAdminSettings({
      allowLocalRegistration: settings.value.allowLocalRegistration,
      allowOidcCreateUser: settings.value.allowOidcCreateUser,
      defaultRole: settings.value.defaultRole,
      workspaceOnboardingMode: settings.value.workspaceOnboardingMode,
      defaultSharedWorkspaceId: settings.value.workspaceOnboardingMode === 'SharedDefaultWorkspace'
        ? (settings.value.defaultSharedWorkspaceId ?? null)
        : undefined,
      providerPolicies: policies
    })
    settings.value = updated
    syncDrafts(updated)
    toast.add({ title: '实例策略已保存并即时生效', color: 'success' })
  } catch (err) {
    toast.add({ title: '保存失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    savingSettings.value = false
  }
}

const overrideItems = [
  { label: '继承全局', value: 'inherit' },
  { label: '强制允许', value: 'allow' },
  { label: '强制关闭', value: 'deny' }
]
</script>

<template>
  <AdminSettingsShell title="认证与注册策略">
    <template #actions>
      <UButton
        v-if="settings"
        size="xs"
        color="primary"
        :loading="savingSettings"
        label="保存策略"
        @click="handleSaveSettings"
      />
    </template>

    <div v-if="loading && !settings" class="space-y-4">
      <USkeleton class="h-32 w-full rounded-xl" />
      <USkeleton class="h-44 w-full rounded-xl" />
    </div>

    <template v-else-if="settings">
      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 class="text-sm font-semibold text-default">全局注册与建号开关</h2>
            <p class="mt-0.5 text-xs text-muted">修改后立即写入数据库并生效，无需重启后端。</p>
          </div>
        </div>

        <div class="grid gap-4 sm:grid-cols-2">
          <div class="flex items-center justify-between gap-3 rounded-lg border border-default bg-default px-4 py-3">
            <div>
              <div class="text-xs font-medium text-default">开放本地自助注册</div>
              <div class="text-xs text-muted">允许匿名访问者通过用户名密码创建账号</div>
            </div>
            <USwitch v-model="settings.allowLocalRegistration" />
          </div>

          <div class="flex items-center justify-between gap-3 rounded-lg border border-default bg-default px-4 py-3">
            <div>
              <div class="text-xs font-medium text-default">允许 OIDC 首次登录建号</div>
              <div class="text-xs text-muted">未绑定的外部身份是否可自主新建本地用户</div>
            </div>
            <USwitch v-model="settings.allowOidcCreateUser" />
          </div>
        </div>
      </section>

      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
        <div>
          <h2 class="text-sm font-semibold text-default">新用户工作区归属策略</h2>
          <p class="mt-0.5 text-xs text-muted">决定新注册或管理员创建的用户首次进入实例时归属的工作区模式。</p>
        </div>

        <div class="grid gap-4 sm:grid-cols-2">
          <UFormField label="归属模式">
            <USelect
              v-model="settings.workspaceOnboardingMode"
              :items="onboardingModeItems"
              size="sm"
              class="w-full"
            />
          </UFormField>

          <UFormField
            v-if="settings.workspaceOnboardingMode === 'SharedDefaultWorkspace'"
            label="默认加入的共享工作区"
          >
            <USelect
              v-model="defaultSharedWorkspaceIdModel"
              :items="sharedWorkspaceItems"
              placeholder="选择默认共享工作区"
              size="sm"
              class="w-full"
            />
          </UFormField>
        </div>
      </section>

      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
        <div>
          <h2 class="text-sm font-semibold text-default">OIDC 提供方细粒度策略</h2>
          <p class="mt-0.5 text-xs text-muted">凭据仍由部署配置静态托管，此处不回传密钥。</p>
        </div>

        <div v-if="settings.configuredProviders.length > 0" class="space-y-3">
          <div
            v-for="p in settings.configuredProviders"
            :key="p.key"
            class="grid items-end gap-3 rounded-lg border border-default bg-default p-4 sm:grid-cols-12"
          >
            <div class="sm:col-span-3 min-w-0">
              <div class="text-xs font-medium text-default truncate">
                {{ p.displayName }} <span class="font-mono text-muted">({{ p.key }})</span>
              </div>
              <div class="text-xs text-muted truncate">{{ p.authority }}</div>
            </div>
            <div class="sm:col-span-3">
              <UFormField label="建号覆盖">
                <USelect v-model="providerDraft[p.key]!.allowCreateUserOverride" :items="overrideItems" size="xs" class="w-full" />
              </UFormField>
            </div>
            <div class="sm:col-span-4">
              <UFormField label="允许用户组（逗号分隔）">
                <UInput
                  v-model="providerDraft[p.key]!.allowedGroupsText"
                  size="xs"
                  placeholder="留空表示不限制"
                  :ui="{ base: 'text-base sm:text-xs' }"
                  class="w-full"
                />
              </UFormField>
            </div>
            <div class="sm:col-span-2 flex items-center gap-2 pb-1">
              <UCheckbox v-model="providerDraft[p.key]!.requireInvite" label="需邀请码" size="sm" />
            </div>
          </div>
        </div>
        <p v-else class="text-xs text-muted">当前部署未配置任何 OIDC Provider。</p>

        <div class="flex justify-end border-t border-default pt-4">
          <UButton size="sm" color="primary" :loading="savingSettings" label="保存策略" @click="handleSaveSettings" />
        </div>
      </section>
    </template>
  </AdminSettingsShell>
</template>
