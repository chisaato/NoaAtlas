<template>
  <UApp>
    <!-- 离线状态 / 待同步队列横幅（点击展开同步队列抽屉） -->
    <button
      v-if="!pwa.isOnline.value || sync.totalAttentionCount.value > 0"
      type="button"
      class="pt-safe flex w-full items-center justify-between gap-3 border-b px-4 py-2 text-left text-xs text-default transition-colors"
      :class="sync.conflictCount.value > 0 || sync.failedCount.value > 0
        ? 'border-error/40 bg-error/10 hover:bg-error/15'
        : 'border-warning/40 bg-warning/10 hover:bg-warning/15'"
      role="status"
      aria-live="polite"
      @click="sync.drawerOpen.value = true"
    >
      <div class="flex min-w-0 items-center gap-2">
        <UIcon
          :name="sync.syncing.value ? 'i-lucide-refresh-cw' : (!pwa.isOnline.value ? 'i-lucide-wifi-off' : 'i-lucide-cloud-upload')"
          class="size-4 shrink-0"
          :class="[
            sync.syncing.value ? 'animate-spin text-primary' : (sync.conflictCount.value > 0 || sync.failedCount.value > 0 ? 'text-error' : 'text-warning')
          ]"
          aria-hidden="true"
        />
        <span class="truncate">{{ bannerMessage }}</span>
      </div>
      <span class="shrink-0 font-medium text-primary">查看队列</span>
    </button>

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

    <!-- 动态分包离线加载失败友好降级条 -->
    <div
      v-if="chunkLoadFailed"
      class="flex items-center justify-between gap-3 border-b border-error/40 bg-error/10 px-4 py-2.5 text-xs text-default"
      role="alert"
    >
      <span class="truncate">当前页面资源尚未缓存或加载失败，请联网后重试。</span>
      <div class="flex shrink-0 items-center gap-1.5">
        <UButton size="xs" color="error" variant="soft" label="重试加载" @click="reloadPage" />
        <UButton size="xs" color="neutral" variant="ghost" label="返回工作台" to="/" @click="chunkLoadFailed = false" />
      </div>
    </div>

    <NuxtPage />
    <SyncQueueDrawer />
  </UApp>
</template>

<script setup lang="ts">
const api = useAtlasApi()
const pwa = usePwa()
const sync = useOfflineSync()
const chunkLoadFailed = ref(false)

const bannerMessage = computed(() => {
  if (!pwa.isOnline.value) {
    return sync.totalAttentionCount.value > 0
      ? `离线中 · 待同步 ${sync.pendingCount.value} 条${sync.conflictCount.value > 0 ? ` · ${sync.conflictCount.value} 条冲突` : ''}`
      : '当前处于离线状态，恢复网络后将自动同步。'
  }
  if (sync.syncing.value) {
    return `正在同步离线修改（剩余 ${sync.pendingCount.value} 条）…`
  }
  if (sync.conflictCount.value > 0) {
    return `${sync.conflictCount.value} 条离线修改发生正文冲突，请点击处理。`
  }
  if (sync.failedCount.value > 0) {
    return `${sync.failedCount.value} 条离线修改同步失败，请点击重试。`
  }
  return `待同步 ${sync.pendingCount.value} 条离线修改`
})

onMounted(() => {
  sync.bindAutoSyncListeners()
  void sync.hydrateOutbox()
  window.addEventListener('vite:preloadError', handlePreloadError)
})

onUnmounted(() => {
  window.removeEventListener('vite:preloadError', handlePreloadError)
})

function handlePreloadError(event: Event) {
  event.preventDefault()
  chunkLoadFailed.value = true
}

function reloadPage() {
  chunkLoadFailed.value = false
  window.location.reload()
}

async function retrySession() {
  const status = await api.authClient.refreshSession()
  if (status === 'refreshed') {
    api.authTransientMessage.value = null
    void sync.flushQueue()
  }
}
</script>
