<template>
  <UApp>
    <!-- 离线状态横幅 -->
    <div
      v-if="!pwa.isOnline.value"
      class="pt-safe flex items-center justify-between gap-3 border-b border-warning/40 bg-warning/10 px-4 py-2 text-xs text-default"
      role="status"
      aria-live="polite"
    >
      <div class="flex min-w-0 items-center gap-2">
        <UIcon name="i-lucide-wifi-off" class="size-4 shrink-0 text-warning" aria-hidden="true" />
        <span class="truncate">当前处于离线状态，恢复网络后将自动同步。</span>
      </div>
    </div>

    <!-- 认证/后端连接暂态异常横幅 -->
    <div
      v-else-if="api.authTransientMessage.value"
      class="pt-safe flex items-center justify-between gap-3 border-b border-warning/40 bg-warning/10 px-4 py-2 text-xs text-default"
      role="status"
    >
      <div class="flex min-w-0 items-center gap-2">
        <UIcon name="i-lucide-wifi-off" class="size-4 shrink-0 text-warning" aria-hidden="true" />
        <span class="truncate">{{ api.authTransientMessage.value }}</span>
      </div>
      <UButton
        size="xs"
        color="warning"
        variant="soft"
        label="重试连接"
        class="shrink-0"
        @click="retrySession"
      />
    </div>

    <!-- PWA 新版本更新提示条 -->
    <div
      v-if="pwa.needRefresh.value"
      class="pt-safe flex items-center justify-between gap-3 border-b border-primary/30 bg-primary/10 px-4 py-2 text-xs text-default"
      role="status"
      aria-live="polite"
    >
      <div class="flex min-w-0 items-center gap-2">
        <UIcon name="i-lucide-sparkles" class="size-4 shrink-0 text-primary" aria-hidden="true" />
        <span class="truncate">发现新版本，刷新即可应用更新。</span>
      </div>
      <div class="flex shrink-0 items-center gap-1.5">
        <UButton
          size="xs"
          color="primary"
          variant="solid"
          label="立即刷新"
          @click="pwa.applyUpdate()"
        />
        <UButton
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-x"
          aria-label="稍后提醒"
          @click="pwa.dismissUpdate()"
        />
      </div>
    </div>

    <NuxtPage />
  </UApp>
</template>

<script setup lang="ts">
const api = useAtlasApi()
const pwa = usePwa()

async function retrySession() {
  const status = await api.authClient.refreshSession()
  if (status === 'refreshed') {
    api.authTransientMessage.value = null
  }
}
</script>
