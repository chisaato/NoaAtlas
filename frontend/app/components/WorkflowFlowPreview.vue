<script setup lang="ts">
import { CATEGORY_META, type StateCategory } from '~/types/atlas'

export interface PreviewStateNode {
  key: string
  name: string
  category: StateCategory
  color: string
  isDefault?: boolean
}

export interface PreviewTransitionEdge {
  fromKey: string
  toKey: string
}

const props = withDefaults(defineProps<{
  states: PreviewStateNode[]
  transitions?: PreviewTransitionEdge[]
  strictTransitions?: boolean
}>(), {
  transitions: () => [],
  strictTransitions: false
})

const NODE_W = 124
const NODE_H = 44
const GAP_X = 36
const PAD_X = 16
const TOP_Y = 38

const layout = computed(() => {
  const nodes = props.states.map((s, idx) => ({
    ...s,
    idx,
    x: PAD_X + idx * (NODE_W + GAP_X),
    y: TOP_Y
  }))
  const byKey = new Map(nodes.map(n => [n.key, n]))

  const edges: Array<{ key: string; d: string; isBackward: boolean }> = []
  if (props.strictTransitions) {
    for (const edge of props.transitions) {
      const from = byKey.get(edge.fromKey)
      const to = byKey.get(edge.toKey)
      if (!from || !to || from.key === to.key) continue
      const isBackward = to.idx < from.idx
      if (!isBackward && to.idx === from.idx + 1) {
        const x1 = from.x + NODE_W
        const y1 = from.y + NODE_H / 2
        const x2 = to.x
        const y2 = to.y + NODE_H / 2
        edges.push({ key: `${edge.fromKey}->${edge.toKey}`, d: `M ${x1} ${y1} L ${x2} ${y2}`, isBackward: false })
      } else if (!isBackward) {
        const x1 = from.x + NODE_W / 2
        const y1 = from.y
        const x2 = to.x + NODE_W / 2
        const y2 = to.y
        const lift = Math.min(28, 12 + (to.idx - from.idx) * 6)
        edges.push({
          key: `${edge.fromKey}->${edge.toKey}`,
          d: `M ${x1} ${y1} Q ${(x1 + x2) / 2} ${y1 - lift} ${x2} ${y2}`,
          isBackward: false
        })
      } else {
        const x1 = from.x + NODE_W / 2
        const y1 = from.y + NODE_H
        const x2 = to.x + NODE_W / 2
        const y2 = to.y + NODE_H
        const drop = Math.min(34, 14 + (from.idx - to.idx) * 6)
        edges.push({
          key: `${edge.fromKey}->${edge.toKey}`,
          d: `M ${x1} ${y1} Q ${(x1 + x2) / 2} ${y1 + drop} ${x2} ${y2}`,
          isBackward: true
        })
      }
    }
  } else {
    for (let i = 0; i < nodes.length - 1; i++) {
      const from = nodes[i]!
      const to = nodes[i + 1]!
      const x1 = from.x + NODE_W
      const y1 = from.y + NODE_H / 2
      const x2 = to.x
      const y2 = to.y + NODE_H / 2
      edges.push({ key: `${from.key}->${to.key}`, d: `M ${x1} ${y1} L ${x2} ${y2}`, isBackward: false })
    }
  }

  const width = Math.max(320, PAD_X * 2 + nodes.length * NODE_W + Math.max(0, nodes.length - 1) * GAP_X)
  const height = TOP_Y + NODE_H + 42
  return { nodes, edges, width, height }
})
</script>

<template>
  <div class="rounded-lg border border-default bg-elevated/25 p-3 space-y-2">
    <div class="flex flex-wrap items-center justify-between gap-2 text-xs text-muted">
      <span class="font-medium text-default">状态流预览</span>
      <div class="flex items-center gap-2">
        <UBadge :color="strictTransitions ? 'warning' : 'neutral'" variant="subtle" size="xs">
          {{ strictTransitions ? `严格流转 · ${transitions.length} 条边` : '宽松自由互转' }}
        </UBadge>
      </div>
    </div>

    <div v-if="states.length === 0" class="py-4 text-center text-xs text-muted">
      暂无状态节点
    </div>

    <div v-else class="overflow-x-auto pb-1">
      <svg
        :width="layout.width"
        :height="layout.height"
        :viewBox="`0 0 ${layout.width} ${layout.height}`"
        class="block max-w-none"
      >
        <defs>
          <marker id="wf-arrow-fwd" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="5" markerHeight="5" orient="auto">
            <path d="M 0 1 L 8 4 L 0 7 z" fill="#6366f1" />
          </marker>
          <marker id="wf-arrow-back" viewBox="0 0 8 8" refX="7" refY="4" markerWidth="5" markerHeight="5" orient="auto">
            <path d="M 0 1 L 8 4 L 0 7 z" fill="#94a3b8" />
          </marker>
        </defs>

        <path
          v-for="edge in layout.edges"
          :key="edge.key"
          :d="edge.d"
          fill="none"
          :stroke="edge.isBackward ? '#94a3b8' : '#6366f1'"
          :stroke-width="edge.isBackward ? 1.25 : 1.5"
          :stroke-dasharray="edge.isBackward ? '4 3' : undefined"
          :marker-end="edge.isBackward ? 'url(#wf-arrow-back)' : 'url(#wf-arrow-fwd)'"
        />

        <g
          v-for="node in layout.nodes"
          :key="node.key"
          :transform="`translate(${node.x}, ${node.y})`"
        >
          <rect
            x="0"
            y="0"
            :width="NODE_W"
            :height="NODE_H"
            rx="8"
            class="fill-white dark:fill-zinc-900 stroke-zinc-300 dark:stroke-zinc-700"
            stroke-width="1"
          />
          <circle cx="14" cy="17" r="4" :fill="node.color || '#64748b'" />
          <text x="24" y="20" font-size="12" font-weight="600" class="fill-zinc-900 dark:fill-zinc-100">
            {{ node.name.length > 7 ? `${node.name.slice(0, 6)}…` : node.name }}
          </text>
          <text x="14" y="35" font-size="11" class="fill-zinc-500 dark:fill-zinc-400">
            {{ CATEGORY_META[node.category].label }}{{ node.isDefault ? ' · 默认' : '' }}
          </text>
        </g>
      </svg>
    </div>
  </div>
</template>
