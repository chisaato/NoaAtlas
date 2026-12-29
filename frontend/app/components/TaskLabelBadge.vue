<script setup lang="ts">
import type { TaskLabelBadge } from '~/types/atlas'

const props = withDefaults(defineProps<{
  label: Pick<TaskLabelBadge, 'name' | 'color' | 'groupName' | 'scope'>
  size?: 'xs' | 'sm'
  removable?: boolean
  showScope?: boolean
  maxWidthClass?: string
}>(), {
  size: 'xs',
  removable: false,
  showScope: false,
  maxWidthClass: 'max-w-full'
})

const emit = defineEmits<{
  remove: []
}>()

const badgeTitle = computed(() => {
  const parts: string[] = []
  if (props.label.groupName) {
    parts.push(`${props.label.groupName}: ${props.label.name}`)
  } else {
    parts.push(props.label.name)
  }
  if (props.label.scope === 'project') {
    parts.push('项目专属')
  }
  return parts.join(' · ')
})
</script>

<template>
  <span
    class="inline-flex min-w-0 items-center gap-1.5 rounded-lg border border-default/80 bg-elevated/60 text-xs text-default"
    :class="[maxWidthClass, size === 'sm' ? 'px-2 py-0.5 leading-5' : 'px-1.5 py-0.5 leading-4']"
    :title="badgeTitle"
  >
    <span
      class="size-2 shrink-0 rounded-full"
      :style="{ backgroundColor: label.color || '#64748b' }"
    />
    <span class="truncate">{{ label.name }}</span>
    <span
      v-if="showScope && label.scope === 'project'"
      class="shrink-0 text-xs text-muted"
    >
      项目
    </span>
    <button
      v-if="removable"
      type="button"
      class="ml-0.5 inline-flex shrink-0 items-center justify-center rounded text-muted hover:text-default focus-visible:outline-none"
      :aria-label="`移除标签 ${label.name}`"
      @click.stop="emit('remove')"
    >
      <UIcon name="i-lucide-x" class="size-3" />
    </button>
  </span>
</template>
