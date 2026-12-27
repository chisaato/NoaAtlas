<script setup lang="ts">
defineProps<{
  label: string
}>()
</script>

<template>
  <span class="inline-flex items-center gap-1 rounded-full bg-primary/12 px-2 py-0.5 text-xs font-medium text-primary">
    <UIcon name="i-lucide-sparkles" class="size-3 shrink-0" />
    <span>Co-authored by {{ label }}</span>
  </span>
</template>
