<script setup lang="ts">
import { handleAuthPageError } from '~/utils/authError'
import type { AdminProviderPolicy, AdminSettingsResponse, SignupPolicy } from '~/types/atlas'
import {
  INHERIT_POLICY_VALUE,
  LOCAL_REGISTRATION_POLICY_ITEMS,
  OIDC_SIGNUP_POLICY_ITEMS,
  PROVIDER_POLICY_OVERRIDE_ITEMS
} from '~/utils/signupPolicy'

type ProviderPolicyOverride = SignupPolicy | typeof INHERIT_POLICY_VALUE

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

const providerDraft = reactive<Record<string, { signupPolicyOverride: ProviderPolicyOverride; allowedGroupsText: string }>>({})

function syncDrafts(s: AdminSettingsResponse) {
  for (const p of s.configuredProviders) {
    const existing = s.providerPolicies[p.key]
    providerDraft[p.key] = {
      signupPolicyOverride: existing?.signupPolicyOverride ?? INHERIT_POLICY_VALUE,
      allowedGroupsText: (existing?.allowedGroups ?? []).join(', ')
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
        signupPolicyOverride: draft.signupPolicyOverride === INHERIT_POLICY_VALUE ? null : draft.signupPolicyOverride,
        allowedGroups: draft.allowedGroupsText
          .split(',')
          .map(s => s.trim())
          .filter(Boolean)
      }
    }

    const updated = await api.updateAdminSettings({
      localRegistrationPolicy: settings.value.localRegistrationPolicy,
      oidcSignupPolicy: settings.value.oidcSignupPolicy,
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
      <USkeleton class="h-32 w-full rounded-lg" />
      <USkeleton class="h-44 w-full rounded-lg" />
    </div>

    <template v-else-if="settings">
      <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2 class="text-sm font-semibold text-default">全局注册与建号策略</h2>
            <p class="mt-0.5 text-xs text-muted">修改后立即写入数据库并生效，无需重启后端。</p>
          </div>
        </div>

        <div class="grid gap-4 sm:grid-cols-2">
          <UFormField label="本地自助注册策略" help="关闭：不显示注册入口；仅凭邀请码：注册须提供有效邀请码；公开开放：任何访客可直接注册。">
            <USelect
              v-model="settings.localRegistrationPolicy"
              :items="LOCAL_REGISTRATION_POLICY_ITEMS"
              size="sm"
              class="w-full"
            />
          </UFormField>

          <UFormField label="OIDC 首次登录创号策略" help="未绑定的外部身份首次登录时是否可创建新本地用户；已绑定身份始终可登录。">
            <USelect
              v-model="settings.oidcSignupPolicy"
              :items="OIDC_SIGNUP_POLICY_ITEMS"
              size="sm"
              class="w-full"
            />
          </UFormField>
        </div>
      </section>

      <section class="space-y-2 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <h2 class="text-sm font-semibold text-default">新用户工作区</h2>
        <p class="text-xs text-muted">
          新注册与 OIDC 建号的用户默认创建专属个人工作区；需要拉人加入指定工作区，请在对应工作区的成员管理中操作。
        </p>
      </section>

      <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div>
          <h2 class="text-sm font-semibold text-default">OIDC 提供方细粒度策略</h2>
          <p class="mt-0.5 text-xs text-muted">凭据仍由部署配置静态托管，此处不回传密钥。</p>
        </div>

        <div v-if="settings.configuredProviders.length > 0" class="space-y-3">
          <div
            v-for="p in settings.configuredProviders"
            :key="p.key"
            class="grid items-end gap-3 rounded-lg bg-elevated/30 p-4 sm:grid-cols-12"
          >
            <div class="sm:col-span-3 min-w-0">
              <div class="text-xs font-medium text-default truncate">
                {{ p.displayName }} <span class="font-mono text-muted">({{ p.key }})</span>
              </div>
              <div class="text-xs text-muted truncate">{{ p.authority }}</div>
            </div>
            <div class="sm:col-span-4">
              <UFormField label="建号策略覆盖">
                <USelect v-model="providerDraft[p.key]!.signupPolicyOverride" :items="PROVIDER_POLICY_OVERRIDE_ITEMS" size="xs" class="w-full" />
              </UFormField>
            </div>
            <div class="sm:col-span-5">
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
          </div>
        </div>
        <p v-else class="text-xs text-muted">当前部署未配置任何 OIDC Provider。</p>

        <div class="flex justify-end border-t border-default/60 pt-4">
          <UButton size="sm" color="primary" :loading="savingSettings" label="保存策略" @click="handleSaveSettings" />
        </div>
      </section>
    </template>
  </AdminSettingsShell>
</template>
