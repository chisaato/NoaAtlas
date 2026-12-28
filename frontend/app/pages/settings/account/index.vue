<script setup lang="ts">
import { handleAuthPageError } from '~/utils/authError'
import type { ExternalIdentityItem, PublicAuthConfig } from '~/types/atlas'

useHead({
  title: '登录与安全 · 个人账号 · Noa.Atlas'
})

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const toast = useToast()

const loading = ref(true)
const authConfig = ref<PublicAuthConfig | null>(null)
const hasPassword = ref(false)
const identities = ref<ExternalIdentityItem[]>([])

const passwordForm = reactive({
  currentPassword: '',
  newPassword: ''
})
const savingPassword = ref(false)

async function loadSecurity() {
  loading.value = true
  try {
    const [cfg, idRes] = await Promise.all([
      api.getAuthConfig(),
      api.listIdentities()
    ])
    authConfig.value = cfg
    hasPassword.value = idRes.hasPassword
    identities.value = idRes.identities
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    toast.add({ title: '加载安全设置失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadSecurity()
})

const unboundProviders = computed(() => {
  const boundKeys = new Set(identities.value.map(i => i.providerKey))
  return (authConfig.value?.oidcProviders ?? []).filter(p => !boundKeys.has(p.key))
})

async function handleSavePassword() {
  savingPassword.value = true
  try {
    await api.changePassword({
      currentPassword: hasPassword.value ? passwordForm.currentPassword : undefined,
      newPassword: passwordForm.newPassword
    })
    passwordForm.currentPassword = ''
    passwordForm.newPassword = ''
    toast.add({ title: hasPassword.value ? '密码已更新' : '本地密码已设置', color: 'success' })
    await loadSecurity()
  } catch (err) {
    toast.add({ title: '保存密码失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    savingPassword.value = false
  }
}

async function handleStartLink(providerKey: string) {
  try {
    const returnUrl = `${window.location.origin}/auth/oidc/callback`
    const res = await api.startOidcLink(providerKey, returnUrl)
    window.location.href = res.authorizeUrl
  } catch (err) {
    toast.add({ title: '发起绑定失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleUnlink(identity: ExternalIdentityItem) {
  try {
    await api.unlinkIdentity(identity.id)
    toast.add({ title: `已解绑 ${identity.providerKey}`, color: 'neutral' })
    await loadSecurity()
  } catch (err) {
    toast.add({ title: '解绑失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}
</script>

<template>
  <AccountSettingsShell title="登录与安全">
    <div v-if="loading" class="space-y-4">
      <USkeleton class="h-32 w-full rounded-lg" />
      <USkeleton class="h-36 w-full rounded-lg" />
    </div>

    <template v-else>
      <AccountProfileForm />

      <AttachmentPreviewPrefCard />

      <!-- 本地密码 -->
      <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
        <div>
          <h2 class="text-sm font-semibold text-default">本地密码</h2>
          <p class="mt-0.5 text-xs text-muted">
            {{ hasPassword ? '修改本地登录密码（至少 8 位）。' : '当前账号仅通过外部身份登录；设置本地密码后可直接使用用户名/密码登录，并允许解绑最后一个外部身份。' }}
          </p>
        </div>
        <form class="grid gap-3 sm:grid-cols-2" @submit.prevent="handleSavePassword">
          <UFormField v-if="hasPassword" label="当前密码" required>
            <UInput v-model="passwordForm.currentPassword" type="password" :ui="{ base: 'text-base sm:text-sm' }" class="w-full" />
          </UFormField>
          <UFormField :label="hasPassword ? '新密码' : '设置本地密码'" required>
            <UInput v-model="passwordForm.newPassword" type="password" :ui="{ base: 'text-base sm:text-sm' }" class="w-full" />
          </UFormField>
          <div class="sm:col-span-2">
            <UButton type="submit" size="sm" color="primary" :loading="savingPassword" :label="hasPassword ? '更新密码' : '设置密码'" />
          </div>
        </form>
      </section>

      <!-- 外部身份绑定 -->
      <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
        <div>
          <h2 class="text-sm font-semibold text-default">外部身份绑定 (OIDC)</h2>
          <p class="mt-0.5 text-xs text-muted">可显式绑定多个外部身份；若无本地密码，最后一个外部身份不可解绑。</p>
        </div>

        <div v-if="identities.length === 0" class="text-xs text-muted">暂未绑定外部身份。</div>
        <div v-else class="divide-y divide-default rounded-lg border border-default bg-default">
          <div v-for="item in identities" :key="item.id" class="flex items-center justify-between gap-3 px-4 py-3 text-xs">
            <div class="min-w-0 space-y-0.5">
              <div class="font-medium text-default">
                {{ item.providerKey }} <span class="font-normal text-muted">· {{ item.email || item.subject }}</span>
              </div>
              <div class="truncate font-mono text-xs text-muted">{{ item.issuer }} / {{ item.subject }}</div>
            </div>
            <UButton
              size="xs"
              color="error"
              variant="soft"
              label="解绑"
              :disabled="!item.canUnlink"
              :title="!item.canUnlink ? '请先设置本地密码或绑定其他外部身份' : undefined"
              @click="handleUnlink(item)"
            />
          </div>
        </div>

        <div v-if="unboundProviders.length > 0" class="flex flex-wrap gap-2">
          <UButton
            v-for="provider in unboundProviders"
            :key="provider.key"
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-link"
            :label="`绑定 ${provider.displayName}`"
            @click="handleStartLink(provider.key)"
          />
        </div>
      </section>
    </template>
  </AccountSettingsShell>
</template>
