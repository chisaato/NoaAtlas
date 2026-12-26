<script setup lang="ts">
import type { ApiTokenItem } from '~/types/atlas'

useHead({
  title: '访问令牌 · 个人账号 · Noa.Atlas'
})

const router = useRouter()
const api = useAtlasApi()
const toast = useToast()

const loading = ref(true)
const tokens = ref<ApiTokenItem[]>([])
const newTokenName = ref('')
const revealedToken = ref<string | null>(null)
const creatingToken = ref(false)

async function loadTokens() {
  loading.value = true
  try {
    tokens.value = await api.listTokens()
  } catch (err) {
    if (err instanceof Error && 'status' in err && (err as { status: number }).status === 401) {
      await router.replace('/login?redirect=/settings/account/tokens')
      return
    }
    toast.add({ title: '加载访问令牌失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadTokens()
})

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
  <AccountSettingsShell title="访问令牌">
    <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
      <div>
        <h2 class="text-sm font-semibold text-default">个人访问令牌 (PAT / MCP)</h2>
        <p class="mt-0.5 text-xs text-muted">用于 CLI、脚本与 MCP 客户端访问，令牌明文仅在创建时显示一次。</p>
      </div>

      <form class="flex flex-col gap-2 sm:flex-row" @submit.prevent="handleCreateToken">
        <UInput
          v-model="newTokenName"
          placeholder="令牌备注，例如 Local MCP"
          size="sm"
          :ui="{ base: 'text-base sm:text-sm' }"
          class="min-w-0 flex-1"
        />
        <UButton type="submit" size="sm" color="primary" :loading="creatingToken" label="创建令牌" class="shrink-0 justify-center" />
      </form>

      <div v-if="revealedToken" class="rounded-md border border-success/40 bg-success/10 p-3 text-xs space-y-1">
        <div class="font-medium text-default">请立即复制保存（关闭页面后不再展示）</div>
        <code class="block break-all font-mono text-default">{{ revealedToken }}</code>
      </div>

      <div v-if="loading" class="space-y-2">
        <USkeleton class="h-12 w-full rounded-lg" />
        <USkeleton class="h-12 w-full rounded-lg" />
      </div>

      <div
        v-else-if="tokens.length === 0"
        class="rounded-lg border border-default bg-default px-4 py-6 text-center text-xs text-muted"
      >
        暂无个人访问令牌。
      </div>

      <div v-else class="divide-y divide-default rounded-lg border border-default bg-default">
        <div v-for="tk in tokens" :key="tk.id" class="flex items-center justify-between gap-3 px-4 py-3 text-xs">
          <div class="min-w-0 space-y-0.5">
            <div class="font-medium text-default">
              {{ tk.name }} <span class="font-mono text-muted">{{ tk.tokenPrefix }}…</span>
            </div>
            <div class="text-muted">
              创建于 {{ new Date(tk.createdAt).toLocaleString() }}<span v-if="tk.expiresAt"> · 过期于 {{ new Date(tk.expiresAt).toLocaleString() }}</span>
            </div>
          </div>
          <UButton size="xs" color="error" variant="soft" label="吊销" @click="handleRevokeToken(tk.id)" />
        </div>
      </div>
    </section>
  </AccountSettingsShell>
</template>
