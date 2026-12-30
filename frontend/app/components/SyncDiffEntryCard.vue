<script setup lang="ts">
import type { SyncDiffDecision, SyncDiffItem, SyncDiffStatus } from '~/utils/syncDiffEngine'

const props = withDefaults(defineProps<{
  item: SyncDiffItem
  decision: SyncDiffDecision
  disabled?: boolean
}>(), {
  disabled: false
})

const emit = defineEmits<{
  'update:decision': [decision: SyncDiffDecision]
}>()

const statusMeta = computed<Record<SyncDiffStatus, { label: string; color: 'success' | 'warning' | 'error' | 'info' | 'neutral' }>>(() => ({
  safe_push: { label: '可安全推送', color: 'success' },
  conflict: { label: '存在冲突', color: 'error' },
  remote_missing: { label: '云端已缺失', color: 'warning' },
  already_synced: { label: '已与云端一致', color: 'neutral' },
  depends_on_local: { label: '依赖未同步任务', color: 'info' },
  local_draft_only: { label: '仅本地草稿', color: 'info' },
  fetch_error: { label: '拉取失败', color: 'error' }
}))

const currentBadge = computed(() => statusMeta.value[props.item.status])

const isUnresolvedConflict = computed(
  () => props.item.status === 'conflict' && props.decision === 'unresolved'
)

function decisionLabel(d: SyncDiffDecision): string {
  switch (d) {
    case 'push':
      if (props.item.kind === 'detail_draft') return '提交并清草稿'
      if (props.item.kind === 'outbox_update') return '推送覆盖云端'
      return '推送到云端'
    case 'use_server':
      return '采用云端'
    case 'discard':
      return props.item.kind === 'detail_draft' || props.item.kind === 'composer_draft'
        ? '丢弃草稿'
        : '丢弃本地'
    case 'keep':
      return '暂留草稿'
    case 'skip':
      return '跳过'
    case 'unresolved':
      return '待拍板'
  }
}

function decisionButtonColor(d: SyncDiffDecision, selected: boolean): 'primary' | 'warning' | 'error' | 'neutral' {
  if (!selected) return 'neutral'
  if (d === 'push') return props.item.status === 'conflict' ? 'warning' : 'primary'
  if (d === 'discard') return 'error'
  return 'primary'
}

const taskEditPath = computed(() => {
  if (props.item.kind === 'composer_draft') return '/tasks/new'
  if (props.item.kind === 'detail_draft' && props.item.taskId) {
    return `/tasks/${encodeURIComponent(props.item.taskKey || props.item.taskId)}`
  }
  return null
})
</script>

<template>
  <div
    class="rounded-lg border bg-default p-4 space-y-3 transition-colors"
    :class="isUnresolvedConflict ? 'border-warning/70 bg-warning/5' : 'border-default'"
  >
    <!-- 顶部元信息与任务标识 -->
    <div class="flex flex-wrap items-start justify-between gap-2">
      <div class="min-w-0 space-y-1 flex-1">
        <div class="flex flex-wrap items-center gap-2">
          <UBadge :color="currentBadge.color" variant="subtle" size="sm">
            {{ currentBadge.label }}
          </UBadge>
          <span class="text-xs text-muted">{{ item.kindLabel }}</span>
          <span v-if="item.taskKey" class="font-mono text-xs text-muted break-all">
            {{ item.taskKey }}
          </span>
        </div>
        <div class="text-sm font-semibold text-default break-words">
          {{ item.title }}
        </div>
      </div>

      <div class="flex items-center gap-2 shrink-0">
        <UButton
          v-if="taskEditPath"
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-external-link"
          label="去编辑"
          :to="taskEditPath"
        />
        <span class="font-mono text-xs text-muted tabular-nums">
          {{ new Date(item.createdAt).toLocaleString('zh-CN', { month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' }) }}
        </span>
      </div>
    </div>

    <p v-if="item.errorMessage" class="text-xs text-error break-words">
      {{ item.errorMessage }}
    </p>

    <!-- 字段级并排对比（移动端纵向堆叠，桌面端双栏并排） -->
    <div v-if="item.fields.length > 0" class="space-y-2">
      <div
        v-for="f in item.fields"
        :key="f.field"
        class="rounded-lg border border-default/80 bg-elevated/30 p-3 space-y-2"
      >
        <div class="flex items-center justify-between gap-2">
          <span class="text-xs font-medium text-default">{{ f.label }}</span>
          <UBadge v-if="f.changed" color="warning" variant="soft" size="sm">有差异</UBadge>
          <UBadge v-else color="neutral" variant="soft" size="sm">一致</UBadge>
        </div>

        <div class="grid gap-2.5 sm:grid-cols-2">
          <div class="rounded-md border border-warning/35 bg-warning/5 p-2.5 space-y-1 min-w-0">
            <div class="text-xs font-medium text-warning">本地修改</div>
            <pre class="max-h-36 overflow-y-auto whitespace-pre-wrap break-words font-sans text-xs text-default">{{ f.localValue }}</pre>
          </div>
          <div class="rounded-md border border-info/35 bg-info/5 p-2.5 space-y-1 min-w-0">
            <div class="text-xs font-medium text-info">云端最新</div>
            <pre class="max-h-36 overflow-y-auto whitespace-pre-wrap break-words font-sans text-xs text-default">{{ f.remoteValue }}</pre>
          </div>
        </div>
      </div>
    </div>

    <!-- 策略单选控件 -->
    <div class="flex flex-wrap items-center justify-between gap-2 pt-1 border-t border-default/70">
      <div class="text-xs text-muted">
        <span v-if="isUnresolvedConflict" class="text-warning font-medium">
          请先明确拍板：选择覆盖云端、采用云端或跳过
        </span>
        <span v-else>
          处理策略：
        </span>
      </div>

      <div class="flex flex-wrap items-center gap-1.5" role="radiogroup" :aria-label="`选择 ${item.title} 的同步策略`">
        <UButton
          v-for="opt in item.allowedDecisions"
          :key="opt"
          size="xs"
          :color="decisionButtonColor(opt, decision === opt)"
          :variant="decision === opt ? 'solid' : 'soft'"
          :disabled="disabled"
          :aria-checked="decision === opt"
          role="radio"
          @click="emit('update:decision', opt)"
        >
          {{ decisionLabel(opt) }}
        </UButton>
      </div>
    </div>
  </div>
</template>
