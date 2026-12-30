<script setup lang="ts">
withDefaults(defineProps<{
  error: string | null
  variant?: 'banner' | 'standalone'
}>(), {
  variant: 'banner'
})

const emit = defineEmits<{
  dismiss: []
}>()
</script>

<template>
  <div
    v-if="error"
    class="flex items-center justify-between gap-2 px-3 py-1.5 text-xs text-error"
    :class="variant === 'standalone'
      ? 'rounded-lg border border-error/30 bg-error/10'
      : 'rounded-t-lg border-b border-error/25 bg-error/10'"
  >
    <span>{{ error }}</span>
    <button type="button" class="hover:underline" @click="emit('dismiss')">关闭</button>
  </div>
</template>
