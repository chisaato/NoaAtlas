<script setup lang="ts">
import { handleAuthPageError } from '~/utils/authError'
import { getWorkspacePath } from '~/utils/workspaceRoutes'

useHead({ title: 'Noa.Atlas' })

const route = useRoute()
const router = useRouter()
const ws = useAtlasWorkspace()
const loadError = ref<string | null>(null)

onMounted(async () => {
  try {
    const wsId = await ws.resolveLandingWorkspaceId()
    if (!wsId) {
      loadError.value = '当前账号尚未加入任何工作区'
      return
    }
    await router.replace({
      path: getWorkspacePath(wsId),
      query: route.query
    })
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    loadError.value = err instanceof Error ? err.message : '加载工作区失败'
  }
})
</script>

<template>
  <div class="flex min-h-dvh items-center justify-center p-6">
    <div v-if="loadError" class="max-w-sm space-y-3 text-center">
      <UIcon name="i-lucide-alert-circle" class="mx-auto size-8 text-error" />
      <div class="text-sm font-medium text-default">{{ loadError }}</div>
      <UButton size="sm" color="primary" variant="soft" label="重新登录" to="/login" />
    </div>
    <div v-else class="flex items-center gap-2 text-sm text-muted">
      <UIcon name="i-lucide-loader-2" class="size-4 animate-spin" />
      <span>正在进入工作区…</span>
    </div>
  </div>
</template>
