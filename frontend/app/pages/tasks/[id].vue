<script setup lang="ts">
import { getTaskRouteKey, normalizeTaskRouteParam } from '~/types/atlas'
import { AtlasApiError } from '~/utils/authClient'
import { handleAuthPageError } from '~/utils/authError'
import { getWorkspacePath, getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

useHead({ title: '正在定位任务 · Noa.Atlas' })

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()

const paramId = computed(() => normalizeTaskRouteParam(String(route.params.id ?? '')))
const status = ref<'loading' | 'ambiguous' | 'error'>('loading')
const errorMessage = ref<string | null>(null)

onMounted(async () => {
  if (!paramId.value) {
    status.value = 'error'
    errorMessage.value = '无效的任务标识'
    return
  }
  try {
    // 先确保 workspaces 已加载以便 409 时展示可选工作区列表
    if (!ws.meta.value.loaded) {
      await ws.refreshMetadata().catch(() => {})
    }
    const detail = await api.getTask(paramId.value)
    const canonicalKey = getTaskRouteKey(detail)
    const wsId = detail.workspaceId || ws.activeWorkspaceId.value
    if (!wsId) {
      status.value = 'error'
      errorMessage.value = '无法确定任务所属工作区'
      return
    }
    await router.replace({
      path: getWorkspaceTaskPath(wsId, canonicalKey),
      query: route.query
    })
  } catch (err) {
    if (await handleAuthPageError(err, router, route)) return
    if (err instanceof AtlasApiError && err.status === 409) {
      status.value = 'ambiguous'
      errorMessage.value = '多个工作区中均存在相同短编号的任务，请选择目标工作区：'
      return
    }
    status.value = 'error'
    errorMessage.value = err instanceof AtlasApiError && err.status === 404
      ? '未找到该任务，或当前账号无权访问'
      : (err instanceof Error ? err.message : '读取任务失败')
  }
})
</script>

<template>
  <div class="flex min-h-dvh items-center justify-center p-6">
    <div v-if="status === 'loading'" class="flex items-center gap-2 text-sm text-muted">
      <UIcon name="i-lucide-loader-2" class="size-4 animate-spin" />
      <span>正在定位任务…</span>
    </div>

    <div v-else-if="status === 'ambiguous'" class="max-w-md space-y-4 rounded-lg border border-default bg-elevated/30 p-6 text-center">
      <UIcon name="i-lucide-git-fork" class="mx-auto size-8 text-warning" />
      <div class="space-y-1">
        <h1 class="text-sm font-semibold text-default">存在重名任务编号 ({{ paramId }})</h1>
        <p class="text-xs text-muted">{{ errorMessage }}</p>
      </div>
      <div class="flex flex-col gap-2">
        <UButton
          v-for="item in ws.meta.value.workspaces"
          :key="item.id"
          size="sm"
          color="neutral"
          variant="soft"
          block
          :label="item.name"
          :to="getWorkspaceTaskPath(item.id, paramId)"
        />
      </div>
      <UButton size="xs" color="neutral" variant="ghost" label="返回工作台" to="/" />
    </div>

    <div v-else class="max-w-sm space-y-3 text-center">
      <UIcon name="i-lucide-file-question" class="mx-auto size-8 text-muted" />
      <div class="text-sm font-medium text-default">{{ errorMessage }}</div>
      <UButton
        size="sm"
        color="primary"
        variant="soft"
        label="返回工作台"
        :to="ws.activeWorkspaceId.value ? getWorkspacePath(ws.activeWorkspaceId.value) : '/'"
      />
    </div>
  </div>
</template>
