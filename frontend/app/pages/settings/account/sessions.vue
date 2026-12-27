<script setup lang="ts">
import { handleAuthPageError } from '~/utils/authError'
import type { ActiveSessionItem } from '~/types/atlas'

useHead({
  title: '活跃会话 · 个人账号 · Noa.Atlas'
})

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const toast = useToast()

const loading = ref(true)
const sessions = ref<ActiveSessionItem[]>([])
const loggingOutAll = ref(false)

async function loadSessions() {
  loading.value = true
  try {
    sessions.value = await api.listSessions()
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    toast.add({ title: '加载活跃会话失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadSessions()
})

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
  if (loggingOutAll.value) return
  loggingOutAll.value = true
  try {
    await api.logoutAll()
  } catch {
    // 本地会话已在 logoutAll 的 finally 中清理，远端失败仍跳回登录页
  } finally {
    loggingOutAll.value = false
    await router.replace('/login')
  }
}
</script>

<template>
  <AccountSettingsShell title="活跃会话">
    <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 class="text-sm font-semibold text-default">活跃设备会话</h2>
          <p class="mt-0.5 text-xs text-muted">下线异常设备或一键登出全部会话。</p>
        </div>
        <UButton
          size="xs"
          color="error"
          variant="soft"
          label="退出全部设备"
          :loading="loggingOutAll"
          class="shrink-0"
          @click="handleLogoutAll"
        />
      </div>

      <div v-if="loading" class="space-y-2">
        <USkeleton class="h-14 w-full rounded-lg" />
        <USkeleton class="h-14 w-full rounded-lg" />
      </div>

      <div
        v-else-if="sessions.length === 0"
        class="rounded-lg border border-default bg-default px-4 py-6 text-center text-xs text-muted"
      >
        暂无活跃会话。
      </div>

      <div v-else class="divide-y divide-default rounded-lg border border-default bg-default">
        <div v-for="sess in sessions" :key="sess.familyId" class="flex items-center justify-between gap-3 px-4 py-3 text-xs">
          <div class="min-w-0 space-y-0.5">
            <div class="truncate font-medium text-default">{{ sess.userAgent || '未知客户端' }}</div>
            <div class="text-muted">
              IP: {{ sess.ipAddress || '未知' }} · 最近使用: {{ new Date(sess.lastUsedAt ?? sess.issuedAt).toLocaleString() }}
            </div>
          </div>
          <UButton size="xs" color="neutral" variant="soft" label="下线" @click="handleRevokeSession(sess.familyId)" />
        </div>
      </div>
    </section>
  </AccountSettingsShell>
</template>
