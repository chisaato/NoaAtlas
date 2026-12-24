<script setup lang="ts">
import type {
  ActiveSessionItem,
  ApiTokenItem,
  ExternalIdentityItem,
  PublicAuthConfig
} from '~/types/atlas'

useHead({
  title: '账号与安全 · Noa.Atlas'
})

const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const loading = ref(true)
const authConfig = ref<PublicAuthConfig | null>(null)
const hasPassword = ref(false)
const identities = ref<ExternalIdentityItem[]>([])
const sessions = ref<ActiveSessionItem[]>([])
const tokens = ref<ApiTokenItem[]>([])

const passwordForm = reactive({
  currentPassword: '',
  newPassword: ''
})
const savingPassword = ref(false)

const newTokenName = ref('')
const revealedToken = ref<string | null>(null)
const creatingToken = ref(false)

async function loadAll() {
  loading.value = true
  try {
    await ws.refreshMetadata()
    const [cfg, idRes, sessList, tokenList] = await Promise.all([
      api.getAuthConfig(),
      api.listIdentities(),
      api.listSessions(),
      api.listTokens()
    ])
    authConfig.value = cfg
    hasPassword.value = idRes.hasPassword
    identities.value = idRes.identities
    sessions.value = sessList
    tokens.value = tokenList
  } catch (err) {
    if (err instanceof Error && 'status' in err && (err as { status: number }).status === 401) {
      await router.replace('/login?redirect=/settings/account')
      return
    }
    toast.add({ title: '加载账号信息失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadAll()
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
    await loadAll()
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
    await loadAll()
  } catch (err) {
    toast.add({ title: '解绑失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleRevokeSession(familyId: string) {
  try {
    await api.revokeSession(familyId)
    toast.add({ title: '已下线该会话', color: 'neutral' })
    sessions.value = await api.listSessions()
  } catch (err) {
    toast.add({ title: '操作失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleLogoutAll() {
  await api.logoutAll()
  await router.replace('/login')
}

async function handleLogout() {
  await api.logout()
  await router.replace('/login')
}

async function handleCreateToken() {
  if (!newTokenName.value.trim()) return
  creatingToken.value = true
  try {
    const created = await api.createToken({ name: newTokenName.value.trim() })
    revealedToken.value = created.plainTextToken
    newTokenName.value = ''
    tokens.value = await api.listTokens()
  } catch (err) {
    toast.add({ title: '创建令牌失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    creatingToken.value = false
  }
}

async function handleRevokeToken(id: string) {
  try {
    await api.revokeToken(id)
    tokens.value = await api.listTokens()
  } catch (err) {
    toast.add({ title: '吊销令牌失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}
</script>

<template>
  <div class="min-h-dvh bg-default pb-safe-4">
    <header class="sticky top-0 z-10 border-b border-default bg-default/90 pt-safe backdrop-blur">
      <div class="flex h-13 items-center justify-between gap-2 px-4 sm:px-6">
        <div class="flex items-center gap-2 sm:gap-3 min-w-0">
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-arrow-left"
            aria-label="返回工作台"
            class="shrink-0"
            @click="router.push('/')"
          >
            <span class="hidden sm:inline">返回工作台</span>
          </UButton>
          <span class="text-sm font-semibold text-default truncate">账号与安全</span>
        </div>
        <div class="flex items-center gap-1.5 sm:gap-2 shrink-0">
          <UButton
            v-if="ws.meta.value.me?.isInstanceAdmin"
            size="xs"
            color="primary"
            variant="soft"
            icon="i-lucide-shield"
            label="超管后台"
            @click="router.push('/admin')"
          />
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-log-out"
            aria-label="退出登录"
            @click="handleLogout"
          >
            <span class="hidden sm:inline">退出登录</span>
          </UButton>
        </div>
      </div>
    </header>

    <main class="mx-auto max-w-3xl space-y-6 px-4 py-6 sm:px-6">
      <div v-if="loading" class="space-y-4">
        <USkeleton class="h-24 w-full" />
        <USkeleton class="h-40 w-full" />
      </div>

      <template v-else>
        <!-- 本地密码 -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <div>
            <h2 class="text-sm font-semibold text-default">本地密码</h2>
            <p class="text-xs text-muted">
              {{ hasPassword ? '修改本地登录密码（至少 8 位）。' : '当前账号仅通过外部身份登录；设置本地密码后可直接使用用户名/密码登录，并允许解绑最后一个外部身份。' }}
            </p>
          </div>
          <form class="grid gap-3 sm:grid-cols-2" @submit.prevent="handleSavePassword">
            <UFormField v-if="hasPassword" label="当前密码" required>
              <UInput v-model="passwordForm.currentPassword" type="password" class="w-full" />
            </UFormField>
            <UFormField :label="hasPassword ? '新密码' : '设置本地密码'" required>
              <UInput v-model="passwordForm.newPassword" type="password" class="w-full" />
            </UFormField>
            <div class="sm:col-span-2">
              <UButton type="submit" size="sm" color="primary" :loading="savingPassword" :label="hasPassword ? '更新密码' : '设置密码'" />
            </div>
          </form>
        </section>

        <!-- 外部身份绑定 -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <div>
            <h2 class="text-sm font-semibold text-default">外部身份绑定 (OIDC)</h2>
            <p class="text-xs text-muted">可显式绑定多个外部身份；若无本地密码，最后一个外部身份不可解绑。</p>
          </div>

          <div v-if="identities.length === 0" class="text-xs text-muted">暂未绑定外部身份。</div>
          <div v-else class="divide-y divide-default rounded-lg border border-default bg-default">
            <div v-for="item in identities" :key="item.id" class="flex items-center justify-between gap-3 px-4 py-3 text-xs">
              <div class="min-w-0 space-y-0.5">
                <div class="font-medium text-default">{{ item.providerKey }} <span class="text-muted font-normal">· {{ item.email || item.subject }}</span></div>
                <div class="font-mono text-xs text-muted truncate">{{ item.issuer }} / {{ item.subject }}</div>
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

        <!-- 活跃会话 -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <div class="flex flex-wrap items-center justify-between gap-3">
            <div>
              <h2 class="text-sm font-semibold text-default">活跃设备会话</h2>
              <p class="text-xs text-muted">下线异常设备或一键登出全部会话。</p>
            </div>
            <UButton size="xs" color="error" variant="soft" label="退出全部设备" class="shrink-0" @click="handleLogoutAll" />
          </div>

          <div class="divide-y divide-default rounded-lg border border-default bg-default">
            <div v-for="sess in sessions" :key="sess.familyId" class="flex items-center justify-between gap-3 px-4 py-3 text-xs">
              <div class="min-w-0 space-y-0.5">
                <div class="font-medium text-default truncate">{{ sess.userAgent || '未知客户端' }}</div>
                <div class="text-muted">IP: {{ sess.ipAddress || '未知' }} · 最近使用: {{ new Date(sess.lastUsedAt ?? sess.issuedAt).toLocaleString() }}</div>
              </div>
              <UButton size="xs" color="neutral" variant="soft" label="下线" @click="handleRevokeSession(sess.familyId)" />
            </div>
          </div>
        </section>

        <!-- 个人访问令牌 PAT -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <div>
            <h2 class="text-sm font-semibold text-default">个人访问令牌 (PAT / MCP)</h2>
            <p class="text-xs text-muted">用于 CLI、脚本与 MCP 客户端访问，令牌明文仅在创建时显示一次。</p>
          </div>

          <form class="flex gap-2" @submit.prevent="handleCreateToken">
            <UInput v-model="newTokenName" placeholder="令牌备注，例如 Local MCP" class="flex-1 min-w-0" size="sm" />
            <UButton type="submit" size="sm" color="primary" :loading="creatingToken" label="创建令牌" class="shrink-0" />
          </form>

          <div v-if="revealedToken" class="rounded-md border border-success/40 bg-success/10 p-3 text-xs space-y-1">
            <div class="font-medium text-default">请立即复制保存（关闭页面后不再展示）</div>
            <code class="block break-all font-mono text-default">{{ revealedToken }}</code>
          </div>

          <div class="divide-y divide-default rounded-lg border border-default bg-default">
            <div v-for="tk in tokens" :key="tk.id" class="flex items-center justify-between gap-3 px-4 py-2.5 text-xs">
              <div class="min-w-0 space-y-0.5">
                <div class="font-medium text-default">{{ tk.name }} <span class="font-mono text-muted">{{ tk.tokenPrefix }}…</span></div>
                <div class="text-muted">
                  创建于 {{ new Date(tk.createdAt).toLocaleString() }}<span v-if="tk.expiresAt"> · 过期于 {{ new Date(tk.expiresAt).toLocaleString() }}</span>
                </div>
              </div>
              <UButton
                size="xs"
                color="error"
                variant="soft"
                label="吊销"
                @click="handleRevokeToken(tk.id)"
              />
            </div>
          </div>
        </section>
      </template>
    </main>
  </div>
</template>
