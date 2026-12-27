<script setup lang="ts">
import type { PrincipalKind } from '~/types/atlas'
import { getPrincipalAvatarColor, getPrincipalInitial } from '~/utils/propertySelectors'

const props = withDefaults(defineProps<{
  name?: string | null
  principalId?: string | null
  kind?: PrincipalKind | null
  unassigned?: boolean
  size?: 'xs' | 'sm'
}>(), {
  name: null,
  principalId: null,
  kind: null,
  unassigned: false,
  size: 'xs'
})

const badgeSizeClass = computed(() => (props.size === 'sm' ? 'size-6' : 'size-5'))
const iconSizeClass = computed(() => (props.size === 'sm' ? 'size-3.5' : 'size-3'))
const bgColor = computed(() => getPrincipalAvatarColor(props.principalId || props.name))
const initial = computed(() => getPrincipalInitial(props.name))
</script>

<template>
  <span
    v-if="unassigned"
    class="inline-flex shrink-0 items-center justify-center rounded-full border border-dashed border-muted/60 bg-elevated/60 text-muted"
    :class="badgeSizeClass"
    aria-hidden="true"
  >
    <UIcon name="i-lucide-user" :class="iconSizeClass" />
  </span>

  <span
    v-else-if="kind === 'Agent'"
    class="inline-flex shrink-0 items-center justify-center rounded-full bg-violet-500/15 text-violet-500 ring-1 ring-inset ring-violet-500/30"
    :class="badgeSizeClass"
    aria-hidden="true"
  >
    <UIcon name="i-lucide-bot" :class="iconSizeClass" />
  </span>

  <span
    v-else
    class="inline-flex shrink-0 items-center justify-center rounded-full text-xs font-semibold text-white leading-none select-none"
    :class="badgeSizeClass"
    :style="{ backgroundColor: bgColor }"
    aria-hidden="true"
  >
    {{ initial }}
  </span>
</template>
