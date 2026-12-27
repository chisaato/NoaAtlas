<script setup lang="ts">
import { TASK_SORT_OPTIONS, type TaskSortDir, type TaskSortField } from '~/utils/taskSorting'

withDefaults(defineProps<{
  modelValue: TaskSortField
  dir: TaskSortDir
  ariaLabel?: string
}>(), {
  ariaLabel: '任务排序字段'
})

const emit = defineEmits<{
  'update:modelValue': [value: TaskSortField]
  toggleDir: []
}>()
</script>

<template>
  <div class="flex items-center gap-1.5">
    <span class="text-xs text-muted">排序</span>
    <USelect
      :model-value="modelValue"
      :items="TASK_SORT_OPTIONS"
      size="xs"
      class="w-28"
      :aria-label="ariaLabel"
      @update:model-value="(val) => emit('update:modelValue', val as TaskSortField)"
    />
    <UButton
      size="xs"
      color="neutral"
      variant="outline"
      :icon="dir === 'desc' ? 'i-lucide-arrow-down-wide-narrow' : 'i-lucide-arrow-up-narrow-wide'"
      :aria-label="dir === 'desc' ? '当前降序，点击切换升序' : '当前升序，点击切换降序'"
      @click="emit('toggleDir')"
    />
  </div>
</template>
