<script setup lang="ts">
import type { TaskResolution } from '~/types/atlas'
import { getResolutionIconMeta } from '~/utils/propertySelectors'

const props = withDefaults(defineProps<{
  resolution: TaskResolution | string
  sizeClass?: string
}>(), {
  sizeClass: 'size-3.5'
})

const meta = computed(() => getResolutionIconMeta(props.resolution))
</script>

<template>
  <span class="inline-flex items-center justify-center shrink-0 leading-none" aria-hidden="true">
    <UIcon
      :name="meta.icon"
      :class="[sizeClass, meta.colorClass, 'shrink-0']"
    />
  </span>
</template>
