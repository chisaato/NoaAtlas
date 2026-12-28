<script setup lang="ts">
import { PRIORITY_META, type TaskPriority } from '~/types/atlas'

const COLOR_TEXT_CLASS: Record<'neutral' | 'info' | 'warning' | 'error', string> = {
  error: 'text-error',
  warning: 'text-warning',
  info: 'text-info',
  neutral: 'text-muted'
}

const props = withDefaults(defineProps<{
  priority: TaskPriority
  sizeClass?: string
}>(), {
  sizeClass: 'size-3.5'
})

const colorClass = computed(() => COLOR_TEXT_CLASS[PRIORITY_META[props.priority].color])
</script>

<template>
  <span class="inline-flex items-center justify-center shrink-0 leading-none" aria-hidden="true">
    <UIcon
      :name="PRIORITY_META[priority].icon"
      :class="[sizeClass, colorClass, 'shrink-0']"
    />
  </span>
</template>
