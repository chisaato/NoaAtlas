<template>
  <UApp>
    <div
      v-if="api.authTransientMessage.value"
      class="flex items-center justify-between gap-3 border-b border-warning/40 bg-warning/10 px-4 py-2 text-xs text-default"
      role="status"
    >
      <div class="flex items-center gap-2">
        <UIcon name="i-lucide-wifi-off" class="size-4 text-warning shrink-0" />
        <span>{{ api.authTransientMessage.value }}</span>
      </div>
      <UButton
        size="xs"
        color="warning"
        variant="soft"
        label="重试连接"
        @click="retrySession"
      />
    </div>
    <NuxtPage />
  </UApp>
</template>

<script setup lang="ts">
const api = useAtlasApi()

async function retrySession() {
  const status = await api.authClient.refreshSession()
  if (status === 'refreshed') {
    api.authTransientMessage.value = null
  }
}
</script>
