<script setup lang="ts">
import type { StarMapGraph } from '../types/atlas'
import {
  STARMAP_DEPTH_OPTIONS,
  STARMAP_FANOUT_OPTIONS,
  STARMAP_WINDOW_OPTIONS,
  describeStarMapHint,
  describeStarMapSnapshotBanner,
  formatSnapshotAge,
  isStarMapSnapshotPending
} from '../utils/starMapView'

const props = defineProps<{
  graph: StarMapGraph
  loading?: boolean
}>()

const emit = defineEmits<{
  openFilter: []
}>()

const view = useStarMapView()
const isFocus = computed(() => view.mode.value === 'focus')

// 定时推进，驱动快照完成相对时间展示
const nowMs = ref(Date.now())
let timer: ReturnType<typeof setInterval> | null = null
onMounted(() => {
  timer = setInterval(() => { nowMs.value = Date.now() }, 1000)
})
onBeforeUnmount(() => {
  if (timer) clearInterval(timer)
})

const hint = computed(() => describeStarMapHint(props.graph, view.includeClosed.value))
const snapshotBanner = computed(() => describeStarMapSnapshotBanner(props.graph))
const isSnapshotPending = computed(() => !isFocus.value && isStarMapSnapshotPending(props.graph.snapshotStatus))
const snapshotCompletedAt = computed(() => props.graph.snapshotCompletedAt ?? props.graph.cachedAt)
const snapshotAge = computed(() => formatSnapshotAge(snapshotCompletedAt.value, nowMs.value))
const showTruncationShortcuts = computed(() => !isFocus.value && props.graph.truncated)

function applyActiveOnly() {
  view.includeClosed.value = false
  view.windowDays.value = 0
}

function applyRecentWeek() {
  view.includeClosed.value = true
  view.windowDays.value = 7
}
</script>

<template>
  <div
    class="space-y-2 rounded-lg border px-3 py-2 text-xs"
    :class="hint.tone === 'warning' ? 'border-warning/40 bg-warning/5 text-default' : 'border-default bg-elevated/40 text-muted'"
  >
    <div class="flex flex-wrap items-center justify-between gap-2">
      <div class="flex flex-wrap items-center gap-2 min-w-0">
        <UBadge
          :label="isFocus ? '单任务关联 · 实时' : (graph.isCached ? '全览快照' : '全览 · 最新')"
          :icon="isFocus ? 'i-lucide-crosshair' : 'i-lucide-orbit'"
          color="neutral"
          variant="subtle"
          size="sm"
        />
        <span v-if="isFocus" class="font-medium text-default">{{ view.rootTask.value }}</span>
        <span v-else-if="snapshotCompletedAt" class="tabular-nums">{{ snapshotAge }}生成</span>
        <span v-else-if="isSnapshotPending" class="tabular-nums">首次后台生成中…</span>
        <span class="tabular-nums">{{ hint.text }}</span>
      </div>

      <div class="flex flex-wrap items-center gap-2 shrink-0">
        <template v-if="isFocus">
          <span class="text-muted">深度</span>
          <UFieldGroup size="xs">
            <UButton
              v-for="n in STARMAP_DEPTH_OPTIONS"
              :key="n"
              :label="`${n} 跳`"
              size="xs"
              color="neutral"
              :variant="view.maxDepth.value === n ? 'solid' : 'outline'"
              @click="view.maxDepth.value = n"
            />
          </UFieldGroup>
          <span class="text-muted">每节点上限</span>
          <UFieldGroup size="xs">
            <UButton
              v-for="n in STARMAP_FANOUT_OPTIONS"
              :key="n"
              :label="String(n)"
              size="xs"
              color="neutral"
              :variant="view.maxFanout.value === n ? 'solid' : 'outline'"
              @click="view.maxFanout.value = n"
            />
          </UFieldGroup>
          <UButton
            size="xs"
            color="neutral"
            variant="soft"
            icon="i-lucide-arrow-left"
            label="返回全览图"
            @click="view.backToOverview()"
          />
        </template>
        <template v-else>
          <USwitch
            :model-value="view.includeClosed.value"
            size="xs"
            label="显示已关闭"
            @update:model-value="(val: boolean) => (view.includeClosed.value = val)"
          />
          <USelect
            :model-value="view.windowDays.value"
            :items="STARMAP_WINDOW_OPTIONS"
            :disabled="!view.includeClosed.value"
            size="xs"
            class="w-28"
            @update:model-value="(val: number) => (view.windowDays.value = val)"
          />
          <UButton
            size="xs"
            color="neutral"
            variant="soft"
            icon="i-lucide-refresh-cw"
            :label="isSnapshotPending ? '后台生成中…' : '后台刷新'"
            :disabled="view.refreshSubmitting.value || loading"
            :loading="isSnapshotPending || view.refreshSubmitting.value || loading"
            @click="view.requestOverviewRefresh()"
          />
        </template>
      </div>
    </div>

    <div
      v-if="snapshotBanner"
      class="flex flex-wrap items-center justify-between gap-2 rounded-md border px-2.5 py-1.5"
      :class="snapshotBanner.tone === 'error' ? 'border-error/40 bg-error/5 text-error' : 'border-info/30 bg-info/5 text-default'"
    >
      <div class="flex items-center gap-2 min-w-0">
        <UIcon
          :name="snapshotBanner.tone === 'error' ? 'i-lucide-alert-triangle' : 'i-lucide-loader-circle'"
          class="size-3.5 shrink-0"
          :class="snapshotBanner.tone === 'error' ? 'text-error' : 'text-info animate-spin'"
        />
        <span class="font-medium">{{ snapshotBanner.text }}</span>
        <span v-if="snapshotBanner.detail" class="truncate text-muted">{{ snapshotBanner.detail }}</span>
      </div>
      <UButton
        v-if="snapshotBanner.status === 'Failed'"
        size="xs"
        color="error"
        variant="soft"
        icon="i-lucide-rotate-cw"
        label="重新生成"
        :loading="view.refreshSubmitting.value"
        @click="view.requestOverviewRefresh()"
      />
    </div>

    <div v-if="showTruncationShortcuts" class="flex flex-wrap items-center gap-2">
      <UIcon name="i-lucide-shield-alert" class="size-3.5 shrink-0 text-warning" />
      <span>节点过多，建议收窄：</span>
      <UButton size="xs" color="neutral" variant="soft" label="仅看活跃" @click="applyActiveOnly" />
      <UButton size="xs" color="neutral" variant="soft" label="近 7 天" @click="applyRecentWeek" />
      <UButton size="xs" color="neutral" variant="soft" icon="i-lucide-filter" label="按筛选收窄范围" @click="emit('openFilter')" />
    </div>
  </div>
</template>
