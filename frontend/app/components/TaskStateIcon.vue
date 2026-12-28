<script setup lang="ts">
import type { StateCategory } from '~/types/atlas'
import { getSafeStateColor } from '~/utils/propertySelectors'

const props = withDefaults(defineProps<{
  category?: StateCategory | null
  color?: string | null
  size?: 'xs' | 'sm' | 'md'
}>(), {
  category: 'Open',
  color: null,
  size: 'sm'
})

const strokeColor = computed(() => getSafeStateColor(props.color, props.category))

const sizeClass = computed(() => {
  if (props.size === 'xs') return 'size-3.5'
  if (props.size === 'md') return 'size-5'
  return 'size-4'
})
</script>

<template>
  <span class="inline-flex items-center justify-center shrink-0 leading-none" aria-hidden="true">
    <svg
      viewBox="0 0 16 16"
      fill="none"
      class="shrink-0"
      :class="sizeClass"
    >
      <!-- Closed: 彩色实心圆内嵌白色对勾 -->
      <template v-if="category === 'Closed'">
        <circle cx="8" cy="8" r="6.5" :fill="strokeColor" />
        <path
          d="M5.2 8.2L7.1 10.1L10.9 6.2"
          stroke="#ffffff"
          stroke-width="1.6"
          stroke-linecap="round"
          stroke-linejoin="round"
        />
      </template>

      <!-- Active: 彩色外环 + 半圆进度扇形 -->
      <template v-else-if="category === 'Active'">
        <circle
          cx="8"
          cy="8"
          r="6"
          :stroke="strokeColor"
          stroke-width="1.5"
        />
        <path
          d="M8 3.6A4.4 4.4 0 0 1 8 12.4Z"
          :fill="strokeColor"
        />
      </template>

      <!-- Open: 彩色空心虚线圆环 -->
      <template v-else>
        <circle
          cx="8"
          cy="8"
          r="5.8"
          :stroke="strokeColor"
          stroke-width="1.5"
          stroke-dasharray="2.4 1.8"
        />
      </template>
    </svg>
  </span>
</template>
