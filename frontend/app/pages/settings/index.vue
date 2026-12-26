<script setup lang="ts">
import { SETTINGS_WORKSPACE_PATH } from '~/utils/settingsNav'

await navigateTo(SETTINGS_WORKSPACE_PATH, { replace: true })
</script>

<template>
  <div class="flex min-h-dvh items-center justify-center bg-default p-6 text-xs text-muted">
    正在跳转至工作区设置…
  </div>
</template>
