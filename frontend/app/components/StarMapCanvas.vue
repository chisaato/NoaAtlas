<script setup lang="ts">
import { getTaskRouteKey, type StarMapEdge, type StarMapGraph, type StarMapNode } from '~/types/atlas'

const props = withDefaults(defineProps<{
  graph: StarMapGraph
  loading?: boolean
  includeClosed?: boolean
}>(), {
  loading: false,
  includeClosed: false
})

const emit = defineEmits<{
  selectNode: [nodeId: string]
  'update:includeClosed': [value: boolean]
  openFilter: []
}>()

interface PositionedNode extends StarMapNode {
  x: number
  y: number
  layer: number
}

const NODE_W = 210
const NODE_H = 74
const COL_GAP = 86
const ROW_GAP = 28
const PAD = 48

const hoveredId = ref<string | null>(null)
const scale = ref(1)
const pan = reactive({ x: 24, y: 24 })
const dragging = ref(false)
const dragStart = reactive({ x: 0, y: 0, panX: 0, panY: 0 })
let movedDuringDrag = false

const layout = computed(() => {
  const nodes = props.graph.nodes
  const edges = props.graph.edges
  if (nodes.length === 0) {
    return { nodes: [] as PositionedNode[], edges: [] as Array<StarMapEdge & { d: string }>, width: 800, height: 420 }
  }

  const nodeMap = new Map(nodes.map(n => [n.id, n]))
  const incoming = new Map<string, string[]>()
  const outgoing = new Map<string, string[]>()
  for (const n of nodes) {
    incoming.set(n.id, [])
    outgoing.set(n.id, [])
  }

  for (const e of edges) {
    if ((e.kind === 'Blocks' || e.kind === 'Directed' || e.kind === 'ParentChild') && nodeMap.has(e.source) && nodeMap.has(e.target)) {
      outgoing.get(e.source)!.push(e.target)
      incoming.get(e.target)!.push(e.source)
    }
  }

  // Kahn / longest-path layering
  const inDeg = new Map<string, number>()
  const layerMap = new Map<string, number>()
  const queue: string[] = []

  for (const n of nodes) {
    const deg = incoming.get(n.id)!.length
    inDeg.set(n.id, deg)
    layerMap.set(n.id, 0)
    if (deg === 0) {
      queue.push(n.id)
    }
  }

  while (queue.length > 0) {
    const cur = queue.shift()!
    const curLayer = layerMap.get(cur) ?? 0
    for (const next of outgoing.get(cur) ?? []) {
      layerMap.set(next, Math.max(layerMap.get(next) ?? 0, curLayer + 1))
      const nextDeg = (inDeg.get(next) ?? 1) - 1
      inDeg.set(next, nextDeg)
      if (nextDeg === 0) {
        queue.push(next)
      }
    }
  }

  const columns = new Map<number, StarMapNode[]>()
  let maxLayer = 0
  for (const n of nodes) {
    const layer = layerMap.get(n.id) ?? 0
    maxLayer = Math.max(maxLayer, layer)
    if (!columns.has(layer)) columns.set(layer, [])
    columns.get(layer)!.push(n)
  }

  let maxRows = 1
  for (const list of columns.values()) {
    list.sort((a, b) => Number(a.isImplicit) - Number(b.isImplicit) || a.number - b.number)
    maxRows = Math.max(maxRows, list.length)
  }

  const totalHeight = Math.max(360, PAD * 2 + maxRows * NODE_H + (maxRows - 1) * ROW_GAP)
  const totalWidth = Math.max(720, PAD * 2 + (maxLayer + 1) * NODE_W + maxLayer * COL_GAP)

  const positioned: PositionedNode[] = []
  const posById = new Map<string, PositionedNode>()

  for (let l = 0; l <= maxLayer; l++) {
    const colNodes = columns.get(l) ?? []
    const colHeight = colNodes.length * NODE_H + Math.max(0, colNodes.length - 1) * ROW_GAP
    const startY = Math.max(PAD, (totalHeight - colHeight) / 2)
    colNodes.forEach((n, idx) => {
      const p: PositionedNode = {
        ...n,
        layer: l,
        x: PAD + l * (NODE_W + COL_GAP),
        y: startY + idx * (NODE_H + ROW_GAP)
      }
      positioned.push(p)
      posById.set(n.id, p)
    })
  }

  const routedEdges = edges
    .map((e) => {
      const src = posById.get(e.source)
      const dst = posById.get(e.target)
      if (!src || !dst) return null

      const x1 = src.x + NODE_W
      const y1 = src.y + NODE_H / 2
      const x2 = dst.x
      const y2 = dst.y + NODE_H / 2
      const dx = Math.max(40, Math.abs(x2 - x1) * 0.45)

      const d = x2 >= x1
        ? `M ${x1} ${y1} C ${x1 + dx} ${y1}, ${x2 - dx} ${y2}, ${x2} ${y2}`
        : `M ${x1} ${y1} C ${x1 + 60} ${y1 - 60}, ${x2 - 60} ${y2 - 60}, ${x2} ${y2}`

      return { ...e, d }
    })
    .filter((x): x is StarMapEdge & { d: string } => x !== null)

  return { nodes: positioned, edges: routedEdges, width: totalWidth, height: totalHeight }
})

function isEdgeHighlighted(edge: StarMapEdge) {
  if (!hoveredId.value) return true
  return edge.source === hoveredId.value || edge.target === hoveredId.value
}

function isNodeDimmed(nodeId: string) {
  if (!hoveredId.value || hoveredId.value === nodeId) return false
  return !props.graph.edges.some(
    e => (e.source === hoveredId.value && e.target === nodeId) || (e.target === hoveredId.value && e.source === nodeId)
  )
}

function onPointerDown(e: PointerEvent) {
  // 节点上按下同样进入拖拽态：这样才能准确区分“点击节点”与“按住节点平移”
  dragging.value = true
  movedDuringDrag = false
  dragStart.x = e.clientX
  dragStart.y = e.clientY
  dragStart.panX = pan.x
  dragStart.panY = pan.y
}

function onPointerMove(e: PointerEvent) {
  if (!dragging.value) return
  const dx = e.clientX - dragStart.x
  const dy = e.clientY - dragStart.y
  if (Math.abs(dx) > 3 || Math.abs(dy) > 3) {
    movedDuringDrag = true
  }
  pan.x = dragStart.panX + dx
  pan.y = dragStart.panY + dy
}

function onPointerUp() {
  dragging.value = false
  // click 在 pointerup 之后、下一帧之前派发，需让它读到本次拖拽的 movedDuringDrag，
  // 再延后一帧重置；否则平移后该标记一直为 true，首次点击节点无法打开详情
  requestAnimationFrame(() => {
    movedDuringDrag = false
  })
}

function onWheel(e: WheelEvent) {
  const delta = e.deltaY > 0 ? -0.08 : 0.08
  scale.value = Math.min(1.8, Math.max(0.45, Number((scale.value + delta).toFixed(2))))
}

function resetView() {
  scale.value = 1
  pan.x = 24
  pan.y = 24
}

function truncateTitle(title: string, max = 20) {
  return title.length > max ? `${title.slice(0, max - 1)}…` : title
}

function edgeStrokeColor(edge: { kind: string; color?: string | null }) {
  if (edge.color) return edge.color
  if (edge.kind === 'Blocks') return '#f59e0b'
  if (edge.kind === 'Directed') return '#3b82f6'
  if (edge.kind === 'ParentChild') return '#818cf8'
  if (edge.kind === 'Duplicates') return '#8b5cf6'
  return '#71717a'
}

function colorMarkerId(color: string) {
  return `arrow-c-${color.replace(/[^a-zA-Z0-9]/g, '')}`
}

const arrowMarkerColors = computed(() => {
  const colors = new Set<string>(['#f59e0b', '#3b82f6'])
  for (const edge of layout.value.edges) {
    if (edge.kind === 'Blocks' || edge.kind === 'Directed') {
      colors.add(edgeStrokeColor(edge))
    }
  }
  return Array.from(colors)
})
</script>

<template>
  <div class="space-y-2">
    <!-- 顶部控制条与克制截断提示条 -->
    <div
      class="flex flex-wrap items-center justify-between gap-2 rounded-lg border px-3 py-2 text-xs"
      :class="graph.truncated ? 'border-warning/40 bg-warning/5 text-default' : 'border-default bg-elevated/40 text-muted'"
    >
      <div class="flex flex-wrap items-center gap-2 min-w-0">
        <UIcon
          :name="graph.truncated ? 'i-lucide-shield-alert' : 'i-lucide-sparkles'"
          class="size-3.5 shrink-0"
          :class="graph.truncated ? 'text-warning' : 'text-muted'"
        />

        <span v-if="graph.truncated" class="tabular-nums">
          已聚焦前 {{ graph.nodes.length }} / {{ graph.totalNodeCount }} 个节点（上限 {{ graph.appliedMaxNodes }}）<template v-if="!includeClosed && graph.omittedClosedCount > 0"> · 已省略 {{ graph.omittedClosedCount }} 个已关闭任务</template>
        </span>
        <span v-else-if="!includeClosed && graph.omittedClosedCount > 0" class="tabular-nums">
          已聚焦 {{ graph.nodes.length }} 个活跃节点 · 已省略 {{ graph.omittedClosedCount }} 个已关闭任务
        </span>
        <span v-else class="tabular-nums">
          共展示 {{ graph.nodes.length }} 个{{ includeClosed ? '' : '活跃' }}节点
        </span>

        <UButton
          v-if="graph.truncated"
          size="xs"
          color="neutral"
          variant="soft"
          icon="i-lucide-filter"
          label="按筛选收窄范围"
          @click="emit('openFilter')"
        />
      </div>

      <div class="flex items-center gap-2 shrink-0">
        <USwitch
          :model-value="includeClosed"
          size="xs"
          label="显示已关闭"
          @update:model-value="(val: boolean) => emit('update:includeClosed', val)"
        />
      </div>
    </div>

    <div class="relative h-[calc(100dvh-16rem)] min-h-96 rounded-lg border border-default bg-elevated/30 overflow-hidden select-none">
    <div class="absolute top-3 left-3 z-10 flex flex-wrap items-center gap-2.5 rounded-md border border-default bg-default/90 backdrop-blur px-2.5 py-1.5 text-xs text-muted">
      <span class="inline-flex items-center gap-1.5">
        <span class="h-0.5 w-4 bg-amber-500" />
        阻塞
      </span>
      <span class="inline-flex items-center gap-1.5">
        <span class="h-0.5 w-4 bg-blue-500" />
        有向顺序
      </span>
      <span class="inline-flex items-center gap-1.5">
        <span class="h-0.5 w-4 border-t border-dotted border-zinc-500" />
        关联
      </span>
      <span class="inline-flex items-center gap-1.5">
        <span class="h-0.5 w-4 bg-violet-500" />
        重复
      </span>
      <span class="inline-flex items-center gap-1.5">
        <span class="h-0.5 w-4 border-t border-dashed border-indigo-400" />
        子任务
      </span>
      <span class="inline-flex items-center gap-1.5">
        <span class="size-2 rounded-full bg-emerald-500" />
        可执行
      </span>
    </div>

    <div class="absolute top-3 right-3 z-10 flex items-center gap-1 rounded-md border border-default bg-default/90 backdrop-blur p-1">
      <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-zoom-out" @click="scale = Math.max(0.45, Number((scale - 0.12).toFixed(2)))" />
      <span class="w-11 text-center font-mono text-xs text-muted">{{ Math.round(scale * 100) }}%</span>
      <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-zoom-in" @click="scale = Math.min(1.8, Number((scale + 0.12).toFixed(2)))" />
      <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-maximize-2" @click="resetView" />
    </div>

    <div v-if="loading && graph.nodes.length === 0" class="flex h-full items-center justify-center text-sm text-muted">
      正在构建依赖星图...
    </div>

    <div v-else-if="graph.nodes.length === 0" class="flex h-full items-center justify-center text-sm text-muted">
      当前范围暂无任务节点。
    </div>

    <svg
      v-else
      class="h-full w-full touch-none cursor-grab active:cursor-grabbing"
      @pointerdown="onPointerDown"
      @pointermove="onPointerMove"
      @pointerup="onPointerUp"
      @pointercancel="onPointerUp"
      @pointerleave="onPointerUp"
      @wheel.prevent="onWheel"
    >
      <defs>
        <pattern id="starmap-grid" width="24" height="24" patternUnits="userSpaceOnUse">
          <circle cx="1" cy="1" r="1" fill="currentColor" class="text-muted/20" />
        </pattern>
        <marker
          v-for="color in arrowMarkerColors"
          :id="colorMarkerId(color)"
          :key="color"
          viewBox="0 0 10 10"
          refX="9"
          refY="5"
          markerWidth="6"
          markerHeight="6"
          orient="auto-start-reverse"
        >
          <path d="M 0 1 L 10 5 L 0 9 z" :fill="color" />
        </marker>
        <marker id="arrow-parent" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="5" markerHeight="5" orient="auto-start-reverse">
          <path d="M 0 1 L 10 5 L 0 9 z" fill="#818cf8" />
        </marker>
      </defs>

      <rect width="100%" height="100%" fill="url(#starmap-grid)" />

      <g :transform="`translate(${pan.x}, ${pan.y}) scale(${scale})`">
        <path
          v-for="(edge, idx) in layout.edges"
          :key="idx"
          :d="edge.d"
          fill="none"
          :stroke="edgeStrokeColor(edge)"
          :stroke-width="edge.kind === 'Blocks' ? 2 : 1.5"
          :stroke-dasharray="edge.kind === 'ParentChild' ? '5 4' : edge.kind === 'RelatesTo' ? '2 4' : undefined"
          :marker-end="(edge.kind === 'Blocks' || edge.kind === 'Directed') ? `url(#${colorMarkerId(edgeStrokeColor(edge))})` : edge.kind === 'ParentChild' ? 'url(#arrow-parent)' : undefined"
          :opacity="isEdgeHighlighted(edge) ? 0.9 : 0.18"
        />

        <g
          v-for="node in layout.nodes"
          :key="node.id"
          :data-node-id="node.id"
          :transform="`translate(${node.x}, ${node.y})`"
          class="cursor-pointer active:cursor-grabbing transition-opacity"
          :opacity="isNodeDimmed(node.id) ? 0.35 : 1"
          @mouseenter="hoveredId = node.id"
          @mouseleave="hoveredId = null"
          @click.stop="!movedDuringDrag && emit('selectNode', getTaskRouteKey(node))"
        >
          <rect
            v-if="node.isReady"
            x="-3"
            y="-3"
            :width="NODE_W + 6"
            :height="NODE_H + 6"
            rx="12"
            fill="none"
            stroke="#10b981"
            stroke-width="1.5"
            stroke-opacity="0.55"
          />

          <rect
            x="0"
            y="0"
            :width="NODE_W"
            :height="NODE_H"
            rx="9"
            class="fill-white dark:fill-zinc-900"
            :stroke="hoveredId === node.id ? '#6366f1' : node.stateCategory === 'Closed' ? '#10b981' : '#3f3f46'"
            :stroke-width="hoveredId === node.id ? 2 : 1"
          />

          <circle cx="15" cy="18" r="4.5" :fill="node.stateColor" />

          <text x="26" y="21" font-size="11" font-family="ui-monospace, monospace" class="fill-zinc-500 dark:fill-zinc-400">
            {{ node.displayKey }}
          </text>

          <text
            v-if="node.isReady"
            :x="NODE_W - 12"
            y="21"
            text-anchor="end"
            font-size="10"
            font-weight="600"
            fill="#10b981"
          >
            Ready
          </text>
          <text
            v-else-if="node.unresolvedBlockerCount > 0"
            :x="NODE_W - 12"
            y="21"
            text-anchor="end"
            font-size="10"
            fill="#ef4444"
          >
            阻塞 {{ node.unresolvedBlockerCount }}
          </text>

          <text
            x="12"
            y="43"
            font-size="12.5"
            font-weight="600"
            class="fill-zinc-900 dark:fill-zinc-100"
          >
            {{ node.emoji ? `${node.emoji} ` : '' }}{{ truncateTitle(node.title, 18) }}
          </text>

          <text x="12" y="61" font-size="10.5" class="fill-zinc-500 dark:fill-zinc-400">
            {{ node.stateName }}{{ node.assigneeName ? ` · ${node.assigneeName}` : '' }}
          </text>

          <g v-if="node.childTotal > 0" :transform="`translate(${NODE_W - 58}, 52)`">
            <rect x="0" y="0" width="46" height="6" rx="3" class="fill-zinc-200 dark:fill-zinc-800" />
            <rect
              x="0"
              y="0"
              :width="Math.round((node.childDone / node.childTotal) * 46)"
              height="6"
              rx="3"
              fill="#10b981"
            />
          </g>
        </g>
      </g>
    </svg>
    </div>
  </div>
</template>
