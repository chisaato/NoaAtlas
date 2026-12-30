<script setup lang="ts">
import {
  buildCollapsedDiffRows,
  buildSplitDiffRows,
  computeTextDiff,
  type DiffLine
} from '~/utils/textDiff'

const props = withDefaults(defineProps<{
  remoteText: string
  localText: string
  defaultMode?: 'unified' | 'split'
}>(), {
  defaultMode: 'unified'
})

const mode = ref<'unified' | 'split'>(props.defaultMode)
const expandedIds = ref<Set<string>>(new Set())

watch([() => props.remoteText, () => props.localText], () => {
  expandedIds.value = new Set()
})

const diff = computed(() => computeTextDiff(props.remoteText, props.localText))
const displayRows = computed(() => buildCollapsedDiffRows(diff.value.lines, 2))
const splitRows = computed(() => buildSplitDiffRows(diff.value.lines))

function toggleExpand(id: string) {
  const next = new Set(expandedIds.value)
  if (next.has(id)) {
    next.delete(id)
  } else {
    next.add(id)
  }
  expandedIds.value = next
}

const DIFF_LINE_STYLE_MAP: Record<DiffLine['kind'], { row: string; prefix: string; prefixClass: string }> = {
  added: { row: 'bg-success/12 text-default', prefix: '+', prefixClass: 'text-success font-semibold' },
  removed: { row: 'bg-error/12 text-default', prefix: '-', prefixClass: 'text-error font-semibold' },
  context: { row: 'text-muted', prefix: ' ', prefixClass: 'text-muted/60' }
}
</script>

<template>
  <div class="min-w-0 space-y-2">
    <!-- 差异摘要与视图切换条 -->
    <div class="flex flex-wrap items-center justify-between gap-2 text-xs">
      <div class="flex flex-wrap items-center gap-1.5">
        <span
          v-if="diff.addedCount > 0"
          class="rounded px-1.5 py-0.5 font-mono text-xs bg-success/12 text-success tabular-nums"
        >
          +{{ diff.addedCount }}
        </span>
        <span
          v-if="diff.removedCount > 0"
          class="rounded px-1.5 py-0.5 font-mono text-xs bg-error/12 text-error tabular-nums"
        >
          -{{ diff.removedCount }}
        </span>
        <UBadge
          v-if="diff.whitespaceOnly"
          color="warning"
          variant="subtle"
          size="xs"
          label="仅空白 / 换行差异"
        />
        <span class="text-muted">
          <span class="text-error">- 云端</span> / <span class="text-success">+ 本地</span>
        </span>
      </div>

      <div class="hidden sm:inline-flex items-center gap-1">
        <UButton
          size="xs"
          :color="mode === 'unified' ? 'primary' : 'neutral'"
          :variant="mode === 'unified' ? 'soft' : 'ghost'"
          label="差异"
          @click="mode = 'unified'"
        />
        <UButton
          size="xs"
          :color="mode === 'split' ? 'primary' : 'neutral'"
          :variant="mode === 'split' ? 'soft' : 'ghost'"
          label="并排"
          @click="mode = 'split'"
        />
      </div>
    </div>

    <!-- Unified 差异视图（移动端始终采用，即使桌面切过并排也在窄屏自动回退） -->
    <div
      :class="mode === 'unified' ? 'block' : 'block sm:hidden'"
      class="max-h-64 overflow-y-auto rounded-md bg-default/80 font-mono text-xs leading-relaxed"
    >
      <template v-for="(row, idx) in displayRows" :key="row.type === 'collapsed' ? row.id : idx">
        <template v-if="row.type === 'collapsed'">
          <button
            v-if="!expandedIds.has(row.id)"
            type="button"
            class="flex w-full items-center justify-center gap-1.5 bg-elevated/40 px-2.5 py-1 text-xs text-muted transition-colors hover:bg-elevated/70 hover:text-default"
            @click="toggleExpand(row.id)"
          >
            <UIcon name="i-lucide-unfold-vertical" class="size-3.5" />
            <span>展开 {{ row.count }} 行未变更上下文</span>
          </button>
          <template v-else>
            <div
              v-for="(line, li) in row.lines"
              :key="`${row.id}-${li}`"
              class="flex min-w-0 items-start gap-1.5 px-2.5 py-0.5"
              :class="DIFF_LINE_STYLE_MAP[line.kind].row"
            >
              <span class="w-6 shrink-0 select-none text-right text-muted/60 tabular-nums">{{ line.newLineNumber ?? line.oldLineNumber ?? '' }}</span>
              <span class="w-3 shrink-0 select-none text-center" :class="DIFF_LINE_STYLE_MAP[line.kind].prefixClass">{{ DIFF_LINE_STYLE_MAP[line.kind].prefix }}</span>
              <span class="min-w-0 flex-1 whitespace-pre-wrap break-words">{{ line.text || ' ' }}</span>
            </div>
          </template>
        </template>

        <div
          v-else
          class="flex min-w-0 items-start gap-1.5 px-2.5 py-0.5"
          :class="DIFF_LINE_STYLE_MAP[row.line.kind].row"
        >
          <span class="w-6 shrink-0 select-none text-right text-muted/60 tabular-nums">
            {{ row.line.newLineNumber ?? row.line.oldLineNumber ?? '' }}
          </span>
          <span class="w-3 shrink-0 select-none text-center" :class="DIFF_LINE_STYLE_MAP[row.line.kind].prefixClass">
            {{ DIFF_LINE_STYLE_MAP[row.line.kind].prefix }}
          </span>
          <div class="min-w-0 flex-1 whitespace-pre-wrap break-words">
            <span
              v-if="row.line.isBlank && row.line.kind !== 'context'"
              class="inline-flex items-center rounded px-1 py-0 text-xs"
              :class="row.line.kind === 'added' ? 'bg-success/20 text-success' : 'bg-error/20 text-error'"
            >
              ↵ 空行
            </span>
            <template v-else-if="row.line.segments">
              <span
                v-for="(seg, si) in row.line.segments"
                :key="si"
                :class="seg.changed
                  ? (row.line.kind === 'added' ? 'rounded-xs bg-success/28 text-default' : 'rounded-xs bg-error/28 text-default')
                  : ''"
              >{{ seg.text }}</span>
            </template>
            <template v-else>{{ row.line.text || ' ' }}</template>
          </div>
        </div>
      </template>
    </div>

    <!-- Split 并排视图（仅桌面端 sm+ 可见；同行共享 Grid 保证严格对齐与同步滚动） -->
    <div
      v-if="mode === 'split'"
      class="hidden sm:block rounded-md bg-default/80 overflow-hidden"
    >
      <div class="grid grid-cols-2 divide-x divide-default border-b border-default text-xs font-medium">
        <div class="bg-warning/10 px-2.5 py-1 text-warning">本地修改</div>
        <div class="bg-info/10 px-2.5 py-1 text-info">云端最新</div>
      </div>
      <div class="max-h-60 overflow-y-auto font-mono text-xs leading-relaxed">
        <div
          v-for="(row, idx) in splitRows"
          :key="`s-${idx}`"
          class="grid grid-cols-2 divide-x divide-default"
        >
          <div
            class="flex min-w-0 items-start gap-1.5 px-2.5 py-0.5"
            :class="row.left ? DIFF_LINE_STYLE_MAP[row.left.kind].row : 'bg-elevated/20 text-muted/40'"
          >
            <span class="w-6 shrink-0 select-none text-right text-muted/60 tabular-nums">{{ row.left?.newLineNumber ?? '' }}</span>
            <div class="min-w-0 flex-1 whitespace-pre-wrap break-words">
              <span
                v-if="row.left?.isBlank && row.left.kind === 'added'"
                class="inline-flex items-center rounded bg-success/20 px-1 text-xs text-success"
              >
                ↵ 空行
              </span>
              <template v-else-if="row.left?.segments">
                <span
                  v-for="(seg, si) in row.left.segments"
                  :key="si"
                  :class="seg.changed ? 'rounded-xs bg-success/28 text-default' : ''"
                >{{ seg.text }}</span>
              </template>
              <template v-else>{{ row.left?.text || ' ' }}</template>
            </div>
          </div>

          <div
            class="flex min-w-0 items-start gap-1.5 px-2.5 py-0.5"
            :class="row.right ? DIFF_LINE_STYLE_MAP[row.right.kind].row : 'bg-elevated/20 text-muted/40'"
          >
            <span class="w-6 shrink-0 select-none text-right text-muted/60 tabular-nums">{{ row.right?.oldLineNumber ?? '' }}</span>
            <div class="min-w-0 flex-1 whitespace-pre-wrap break-words">
              <span
                v-if="row.right?.isBlank && row.right.kind === 'removed'"
                class="inline-flex items-center rounded bg-error/20 px-1 text-xs text-error"
              >
                ↵ 空行
              </span>
              <template v-else-if="row.right?.segments">
                <span
                  v-for="(seg, si) in row.right.segments"
                  :key="si"
                  :class="seg.changed ? 'rounded-xs bg-error/28 text-default' : ''"
                >{{ seg.text }}</span>
              </template>
              <template v-else>{{ row.right?.text || ' ' }}</template>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
