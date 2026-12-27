<script setup lang="ts">
import { handleAuthPageError } from '~/utils/authError'
import type { InviteCodeItem } from '~/types/atlas'

useHead({
  title: '邀请码 · 超管后台 · Noa.Atlas'
})

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const loading = ref(false)
const invites = ref<InviteCodeItem[]>([])

const newInviteForm = reactive({
  note: '',
  maxUses: 1,
  expiresInDays: 7
})
const revealedInvite = ref<string | null>(null)
const creatingInvite = ref(false)

async function loadInvites() {
  if (!ws.meta.value.me?.isInstanceAdmin) return
  loading.value = true
  try {
    invites.value = await api.listInvites()
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    toast.add({ title: '加载邀请码失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

useOnInstanceAdminReady(() => {
  void loadInvites()
})

async function handleCreateInvite() {
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('生成邀请码')
    return
  }
  creatingInvite.value = true
  try {
    const created = await api.createInvite({
      note: newInviteForm.note.trim() || undefined,
      maxUses: Number(newInviteForm.maxUses) || 1,
      expiresInDays: Number(newInviteForm.expiresInDays) || 7
    })
    revealedInvite.value = created.plainTextCode
    newInviteForm.note = ''
    invites.value = await api.listInvites()
  } catch (err) {
    toast.add({ title: '生成邀请码失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    creatingInvite.value = false
  }
}

async function handleRevokeInvite(id: string) {
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('作废邀请码')
    return
  }
  try {
    await api.revokeInvite(id)
    invites.value = await api.listInvites()
  } catch (err) {
    toast.add({ title: '作废失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}
</script>

<template>
  <AdminSettingsShell title="邀请码">
    <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
      <div>
        <h2 class="text-sm font-semibold text-default">生成邀请码</h2>
        <p class="mt-0.5 text-xs text-muted">邀请码明文仅在生成时展示一次，请妥善保存。</p>
      </div>

      <form class="flex flex-wrap items-end gap-3" @submit.prevent="handleCreateInvite">
        <UFormField label="备注" class="w-full sm:flex-1 sm:min-w-48">
          <UInput
            v-model="newInviteForm.note"
            size="sm"
            placeholder="例如 工程部首批开通"
            :ui="{ base: 'text-base sm:text-sm' }"
            class="w-full"
          />
        </UFormField>
        <UFormField label="最大次数" class="w-[calc(50%-0.375rem)] sm:w-28">
          <UInput v-model.number="newInviteForm.maxUses" type="number" min="1" size="sm" :ui="{ base: 'text-base sm:text-sm' }" class="w-full" />
        </UFormField>
        <UFormField label="有效天数" class="w-[calc(50%-0.375rem)] sm:w-28">
          <UInput v-model.number="newInviteForm.expiresInDays" type="number" min="1" size="sm" :ui="{ base: 'text-base sm:text-sm' }" class="w-full" />
        </UFormField>
        <UButton type="submit" size="sm" color="primary" :loading="creatingInvite" label="生成邀请码" class="w-full sm:w-auto justify-center" />
      </form>

      <div v-if="revealedInvite" class="rounded-md border border-success/40 bg-success/10 p-3 text-xs space-y-1">
        <div class="font-medium text-default">请立即复制保存（明文仅显示这一次）</div>
        <code class="block break-all font-mono text-default">{{ revealedInvite }}</code>
      </div>
    </section>

    <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
      <div class="flex items-center gap-2">
        <h2 class="text-sm font-semibold text-default">历史邀请码</h2>
        <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums">{{ invites.length }}</UBadge>
      </div>

      <div v-if="loading && invites.length === 0" class="space-y-2">
        <USkeleton class="h-12 w-full rounded-lg" />
        <USkeleton class="h-12 w-full rounded-lg" />
      </div>

      <div v-else class="divide-y divide-default rounded-lg border border-default bg-default">
        <div v-if="invites.length === 0" class="px-4 py-6 text-center text-xs text-muted">暂无邀请码。</div>
        <div v-for="inv in invites" :key="inv.id" class="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-xs">
          <div class="min-w-0">
            <span class="font-mono font-medium text-default">{{ inv.codePrefix }}…</span>
            <span class="ml-2 text-muted">{{ inv.note || '无备注' }} · 已用 {{ inv.usedCount }}/{{ inv.maxUses }}</span>
            <span v-if="inv.revokedAt" class="ml-2 text-error">已作废</span>
          </div>
          <UButton v-if="!inv.revokedAt" size="xs" color="error" variant="soft" label="作废" @click="handleRevokeInvite(inv.id)" />
        </div>
      </div>
    </section>
  </AdminSettingsShell>
</template>
