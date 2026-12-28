<script setup lang="ts">
import type { StarMapGraph } from '../types/atlas'
import {
  STARMAP_DEPTH_OPTIONS,
  STARMAP_FANOUT_OPTIONS,
  STARMAP_WINDOW_OPTIONS,
  describeStarMapHint,
  formatSnapshotAge,
  refreshCooldownLeftSeconds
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

// 每秒推进，驱动快照相对时间与刷新冷却倒计时
const nowMs = ref(Date.now())
let timer: ReturnType<typeof setInterval> | null = null
onMounted(() => {
  timer = setInterval(() => { nowMs.value = Date.now() }, 1000)
})
onBeforeUnmount(() => {
  if (timer) clearInterval(timer)
})

const hint = computed(() => describeStarMapHint(props.graph, view.includeClosed.value))
const cooldownLeft = computed(() => refreshCooldownLeftSeconds(view.lastForceRefreshAt.value, nowMs.value))
const snapshotAge = computed(() => formatSnapshotAge(props.graph.cachedAt, nowMs.value))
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
        <span v-else class="tabular-nums">{{ snapshotAge }}生成</span>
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
            :label="cooldownLeft > 0 ? `刷新快照（${cooldownLeft}s）` : '刷新快照'"
            :disabled="cooldownLeft > 0 || loading"
            :loading="loading"
            @click="view.requestForceRefresh()"
          />
        </template>
      </div>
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
