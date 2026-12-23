<script setup lang="ts">
const props = defineProps<{
  modelValue: string
  placeholder?: string
  readonly?: boolean
}>()

const emit = defineEmits<{
  'update:modelValue': [value: string]
  save: [value: string]
  navigateTask: [idOrKey: string]
}>()

const mode = ref<'live' | 'split' | 'source'>('live')
const editingInline = ref(false)
const textareaRef = ref<HTMLTextAreaElement | null>(null)

const draft = computed({
  get: () => props.modelValue,
  set: (v: string) => emit('update:modelValue', v)
})

interface InlineSegment {
  kind: 'text' | 'bold' | 'code' | 'taskRef'
  text: string
  refKey?: string
}

interface ParsedBlock {
  type: 'h1' | 'h2' | 'h3' | 'task' | 'bullet' | 'quote' | 'code' | 'hr' | 'p'
  lineIndex: number
  checked?: boolean
  text: string
  segments: InlineSegment[]
}

function parseInline(text: string): InlineSegment[] {
  const segments: InlineSegment[] = []
  const pattern = /(\*\*[^*]+\*\*|`[^`]+`|(?:^|(?<=\s))(?:#\d+|[A-Z]{2,12}-\d+)(?=\b))/g
  let lastIdx = 0
  let match: RegExpExecArray | null

  while ((match = pattern.exec(text)) !== null) {
    if (match.index > lastIdx) {
      segments.push({ kind: 'text', text: text.slice(lastIdx, match.index) })
    }
    const token = match[0]
    if (token.startsWith('**') && token.endsWith('**')) {
      segments.push({ kind: 'bold', text: token.slice(2, -2) })
    } else if (token.startsWith('`') && token.endsWith('`')) {
      segments.push({ kind: 'code', text: token.slice(1, -1) })
    } else {
      segments.push({ kind: 'taskRef', text: token, refKey: token })
    }
    lastIdx = match.index + token.length
  }

  if (lastIdx < text.length) {
    segments.push({ kind: 'text', text: text.slice(lastIdx) })
  }

  return segments
}

const blocks = computed<ParsedBlock[]>(() => {
  const lines = (props.modelValue || '').split('\n')
  const result: ParsedBlock[] = []
  let inCode = false
  let codeLines: string[] = []
  let codeStart = 0

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i] ?? ''
    if (line.trim().startsWith('```')) {
      if (!inCode) {
        inCode = true
        codeStart = i
        codeLines = []
      } else {
        inCode = false
        result.push({
          type: 'code',
          lineIndex: codeStart,
          text: codeLines.join('\n'),
          segments: []
        })
      }
      continue
    }

    if (inCode) {
      codeLines.push(line)
      continue
    }

    if (/^---+$/.test(line.trim())) {
      result.push({ type: 'hr', lineIndex: i, text: '', segments: [] })
    } else if (line.startsWith('### ')) {
      const text = line.slice(4)
      result.push({ type: 'h3', lineIndex: i, text, segments: parseInline(text) })
    } else if (line.startsWith('## ')) {
      const text = line.slice(3)
      result.push({ type: 'h2', lineIndex: i, text, segments: parseInline(text) })
    } else if (line.startsWith('# ')) {
      const text = line.slice(2)
      result.push({ type: 'h1', lineIndex: i, text, segments: parseInline(text) })
    } else if (/^- \[( |x|X)\] /.test(line)) {
      const checked = line[3]?.toLowerCase() === 'x'
      const text = line.slice(6)
      result.push({ type: 'task', lineIndex: i, checked, text, segments: parseInline(text) })
    } else if (line.startsWith('- ') || line.startsWith('* ')) {
      const text = line.slice(2)
      result.push({ type: 'bullet', lineIndex: i, text, segments: parseInline(text) })
    } else if (line.startsWith('> ')) {
      const text = line.slice(2)
      result.push({ type: 'quote', lineIndex: i, text, segments: parseInline(text) })
    } else {
      result.push({ type: 'p', lineIndex: i, text: line, segments: parseInline(line) })
    }
  }

  if (inCode && codeLines.length > 0) {
    result.push({ type: 'code', lineIndex: codeStart, text: codeLines.join('\n'), segments: [] })
  }

  return result
})

function toggleChecklistLine(lineIndex: number) {
  if (props.readonly) return
  const lines = (props.modelValue || '').split('\n')
  const line = lines[lineIndex]
  if (!line) return
  if (line.startsWith('- [ ] ')) {
    lines[lineIndex] = `- [x] ${line.slice(6)}`
  } else if (/^- \[[xX]\] /.test(line)) {
    lines[lineIndex] = `- [ ] ${line.slice(6)}`
  }
  const next = lines.join('\n')
  emit('update:modelValue', next)
  emit('save', next)
}

function enterEdit() {
  if (props.readonly) return
  editingInline.value = true
  nextTick(() => {
    textareaRef.value?.focus()
  })
}

function handleBlur() {
  editingInline.value = false
  emit('save', props.modelValue)
}
</script>

<template>
  <div class="rounded-lg border border-default/70 bg-default overflow-hidden">
    <div class="flex items-center justify-between border-b border-default/70 bg-elevated/30 px-3 py-1.5">
      <div class="flex items-center gap-1 text-xs text-muted">
        <UIcon name="i-lucide-file-text" class="size-3.5" />
        <span>Markdown 笔记（支持 `#42` / `KEY-1` 自动跳转）</span>
      </div>
      <div class="flex items-center gap-1">
        <UButton
          size="xs"
          :color="mode === 'live' ? 'primary' : 'neutral'"
          :variant="mode === 'live' ? 'soft' : 'ghost'"
          label="即时渲染"
          @click="mode = 'live'; editingInline = false"
        />
        <UButton
          size="xs"
          class="hidden sm:inline-flex"
          :color="mode === 'split' ? 'primary' : 'neutral'"
          :variant="mode === 'split' ? 'soft' : 'ghost'"
          label="分栏"
          @click="mode = 'split'"
        />
        <UButton
          size="xs"
          :color="mode === 'source' ? 'primary' : 'neutral'"
          :variant="mode === 'source' ? 'soft' : 'ghost'"
          label="源码"
          @click="mode = 'source'"
        />
      </div>
    </div>

    <div
      class="grid"
      :class="mode === 'split' ? 'grid-cols-1 md:grid-cols-2 divide-y md:divide-y-0 md:divide-x divide-default' : 'grid-cols-1'"
    >
      <div v-if="mode === 'source' || mode === 'split' || (mode === 'live' && editingInline)" class="p-4">
        <textarea
          ref="textareaRef"
          v-model="draft"
          rows="7"
          :readonly="readonly"
          :placeholder="placeholder || '支持 Markdown：**加粗**、`代码`、- [ ] 待办项、#42 任务引用...'"
          class="w-full resize-y bg-transparent font-mono text-sm leading-relaxed text-default placeholder:text-muted focus:outline-none"
          @blur="mode === 'live' ? handleBlur() : emit('save', draft)"
          @keydown.meta.s.prevent="emit('save', draft)"
          @keydown.ctrl.s.prevent="emit('save', draft)"
        />
      </div>

      <div
        v-if="mode === 'split' || (mode === 'live' && !editingInline)"
        class="min-h-32 p-4 text-sm leading-relaxed space-y-2 cursor-text"
        @click="mode === 'live' ? enterEdit() : undefined"
      >
        <div v-if="!modelValue?.trim()" class="text-sm text-muted">
          点击编辑描述（支持 `- [ ]` 交互复选框与 `#数字` 任务跳转）
        </div>
        <template v-else>
          <template v-for="(block, idx) in blocks" :key="idx">
            <hr v-if="block.type === 'hr'" class="border-default my-2">
            <pre
              v-else-if="block.type === 'code'"
              class="rounded bg-elevated px-2.5 py-2 font-mono text-xs text-default overflow-x-auto"
            ><code>{{ block.text }}</code></pre>
            <h1 v-else-if="block.type === 'h1'" class="text-base font-semibold text-default pt-1">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <span v-else>{{ seg.text }}</span>
              </template>
            </h1>
            <h2 v-else-if="block.type === 'h2'" class="text-sm font-semibold text-default pt-1">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <span v-else>{{ seg.text }}</span>
              </template>
            </h2>
            <h3 v-else-if="block.type === 'h3'" class="text-xs font-semibold uppercase tracking-wide text-muted pt-1">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'" class="text-default">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs normal-case tracking-normal">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs normal-case tracking-normal text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <span v-else>{{ seg.text }}</span>
              </template>
            </h3>
            <div v-else-if="block.type === 'task'" class="flex items-start gap-2">
              <button
                type="button"
                class="mt-1 flex size-4 shrink-0 items-center justify-center rounded border transition-colors"
                :class="block.checked ? 'border-success bg-success/15 text-success' : 'border-muted hover:border-primary'"
                @click.stop="toggleChecklistLine(block.lineIndex)"
              >
                <UIcon v-if="block.checked" name="i-lucide-check" class="size-3" />
              </button>
              <span :class="{ 'line-through text-muted': block.checked }">
                <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                  <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                  <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                  <button
                    v-else-if="seg.kind === 'taskRef'"
                    type="button"
                    class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                    @click.stop="emit('navigateTask', seg.refKey!)"
                  >
                    {{ seg.text }}
                  </button>
                  <span v-else>{{ seg.text }}</span>
                </template>
              </span>
            </div>
            <div v-else-if="block.type === 'bullet'" class="flex items-start gap-2 pl-1">
              <span class="mt-2 size-1.5 shrink-0 rounded-full bg-muted" />
              <span>
                <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                  <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                  <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                  <button
                    v-else-if="seg.kind === 'taskRef'"
                    type="button"
                    class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                    @click.stop="emit('navigateTask', seg.refKey!)"
                  >
                    {{ seg.text }}
                  </button>
                  <span v-else>{{ seg.text }}</span>
                </template>
              </span>
            </div>
            <blockquote v-else-if="block.type === 'quote'" class="border-l-2 border-primary/50 pl-3 text-muted italic">
              {{ block.text }}
            </blockquote>
            <p v-else-if="block.text" class="text-default">
              <template v-for="(seg, sIdx) in block.segments" :key="sIdx">
                <strong v-if="seg.kind === 'bold'">{{ seg.text }}</strong>
                <code v-else-if="seg.kind === 'code'" class="rounded bg-elevated px-1 py-0.5 font-mono text-xs">{{ seg.text }}</code>
                <button
                  v-else-if="seg.kind === 'taskRef'"
                  type="button"
                  class="rounded bg-primary/10 px-1 py-0.5 font-mono text-xs text-primary hover:underline"
                  @click.stop="emit('navigateTask', seg.refKey!)"
                >
                  {{ seg.text }}
                </button>
                <span v-else>{{ seg.text }}</span>
              </template>
            </p>
            <div v-else class="h-1.5" />
          </template>
        </template>
      </div>
    </div>
  </div>
</template>
