<script setup lang="ts">
const props = withDefaults(defineProps<{
  value: string
  rows: number
  readonly?: boolean
  disabled?: boolean
  placeholder?: string
  textareaClass?: string
  saveOnModS?: boolean
}>(), {
  readonly: false,
  disabled: false,
  placeholder: '',
  textareaClass: 'w-full resize-y bg-transparent font-mono text-base sm:text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none',
  saveOnModS: true
})

const emit = defineEmits<{
  input: [event: Event]
  focus: []
  blur: []
  paste: [event: ClipboardEvent]
  drop: [event: DragEvent]
  save: []
  submitShortcut: []
}>()

const el = ref<HTMLTextAreaElement | null>(null)

function handleKeydown(event: KeyboardEvent) {
  const mod = event.metaKey || event.ctrlKey
  if (!mod) return
  if (props.saveOnModS && event.key.toLowerCase() === 's') {
    event.preventDefault()
    emit('save')
    return
  }
  if (event.key === 'Enter') {
    event.preventDefault()
    emit('submitShortcut')
  }
}

defineExpose({
  el
})
</script>

<template>
  <textarea
    ref="el"
    :value="value"
    :rows="rows"
    :readonly="readonly"
    :disabled="disabled"
    :placeholder="placeholder"
    :class="textareaClass"
    @input="emit('input', $event)"
    @focus="emit('focus')"
    @blur="emit('blur')"
    @paste="emit('paste', $event)"
    @drop="emit('drop', $event)"
    @keydown="handleKeydown"
  />
</template>
