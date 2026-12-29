<script setup lang="ts">
import type { InlineSegment } from '~/utils/markdown'

const props = withDefaults(defineProps<{
  segments: InlineSegment[]
  resolveImageSrc: (url: string) => string
  resetHeadingStyles?: boolean
  boldClass?: string
}>(), {
  resetHeadingStyles: false,
  boldClass: ''
})

const emit = defineEmits<{
  navigateTask: [idOrKey: string]
  openLink: [url: string]
  previewImage: [payload: { url: string; alt: string }]
}>()

const resetClass = computed(() =>
  props.resetHeadingStyles ? 'normal-case tracking-normal' : ''
)
</script>

<template>
  <template v-for="(seg, sIdx) in segments" :key="sIdx">
    <strong v-if="seg.kind === 'bold'" :class="boldClass">{{ seg.text }}</strong>
    <code
      v-else-if="seg.kind === 'code'"
      class="rounded-md bg-elevated px-1 py-0.5 font-mono text-xs"
      :class="resetClass"
    >{{ seg.text }}</code>
    <button
      v-else-if="seg.kind === 'taskRef'"
      type="button"
      class="rounded-md bg-primary/12 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
      :class="resetClass"
      @click.stop="emit('navigateTask', seg.refKey!)"
    >
      {{ seg.text }}
    </button>
    <a
      v-else-if="seg.kind === 'link'"
      :href="seg.url"
      class="text-primary hover:underline"
      :class="resetClass"
      @click.stop.prevent="emit('openLink', seg.url!)"
    >{{ seg.text }}</a>
    <img
      v-else-if="seg.kind === 'image' && resolveImageSrc(seg.url!)"
      :src="resolveImageSrc(seg.url!)"
      :alt="seg.text"
      class="my-2 max-h-80 cursor-zoom-in rounded-lg border border-default/60 object-contain"
      @click.stop="emit('previewImage', { url: seg.url!, alt: seg.text })"
    >
    <span
      v-else-if="seg.kind === 'image'"
      class="text-xs text-muted"
      :class="resetClass"
    >[图片: {{ seg.text || 'image' }}]</span>
    <span v-else>{{ seg.text }}</span>
  </template>
</template>
