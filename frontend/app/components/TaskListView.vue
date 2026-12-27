<script setup lang="ts">
import { PRIORITY_META, type TaskItem } from '~/types/atlas'

defineProps<{
  tasks: TaskItem[]
  loading?: boolean
  showProjectBadge?: boolean
  compact?: boolean
}>()

const emit = defineEmits<{
  select: [task: TaskItem]
  toggleComplete: [task: TaskItem]
}>()
</script>

<template>
  <div class="rounded-lg border border-default bg-default overflow-hidden">
    <div v-if="loading && tasks.length === 0" class="divide-y divide-default">
      <div v-for="n in 5" :key="n" class="flex items-center gap-3 px-4 py-3">
        <USkeleton class="size-4 rounded-full" />
        <USkeleton class="h-4 w-18" />
        <USkeleton class="h-4 flex-1" />
        <USkeleton class="h-5 w-16" />
      </div>
    </div>

    <div v-else-if="tasks.length === 0" class="py-12 text-center text-sm text-muted">
      当前筛选下暂无任务，点击右上角「新建任务」或按 C 键创建。
    </div>

    <div v-else class="divide-y divide-default">
      <div
        v-for="task in tasks"
        :key="task.id"
        class="group flex items-start sm:items-center gap-2 sm:gap-3 px-3 sm:px-4 hover:bg-elevated/50 transition-colors cursor-pointer"
        :class="compact ? 'py-2' : 'py-2.5'"
        @click="emit('select', task)"
      >
        <button
          type="button"
          class="flex size-11 -ml-2.5 -my-1.5 shrink-0 items-center justify-center rounded-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary sm:size-7 sm:-ml-1 sm:my-0"
          :aria-label="task.stateCategory === 'Closed' ? '重新打开任务' : '标记为已完成'"
          @click.stop="emit('toggleComplete', task)"
        >
          <span
            class="flex size-5 items-center justify-center rounded-full border transition-colors"
            :class="task.stateCategory === 'Closed'
              ? 'border-success bg-success/15 text-success'
              : task.stateCategory === 'Active'
                ? 'border-warning bg-warning/10 text-warning hover:border-success'
                : 'border-muted text-transparent hover:border-primary'"
          >
            <UIcon
              :name="task.stateCategory === 'Closed' ? 'i-lucide-check' : task.stateCategory === 'Active' ? 'i-lucide-play' : 'i-lucide-check'"
              class="size-3"
            />
          </span>
        </button>

        <div class="min-w-0 flex-1 flex flex-col gap-1 sm:flex-row sm:items-center sm:gap-3">
          <!-- 桌面端左侧定宽任务编号 -->
          <span class="hidden sm:inline-block shrink-0 font-mono text-xs text-muted w-20 truncate tabular-nums">
            {{ task.displayKey }}
          </span>

          <!-- 第一行（移动端）/ 标题主体（桌面端） -->
          <div class="min-w-0 flex-1 flex items-center gap-1.5 sm:gap-2">
            <span v-if="task.emoji" class="shrink-0 text-sm leading-none">{{ task.emoji }}</span>
            <span
              class="min-w-0 flex-1 text-sm text-default line-clamp-2 sm:line-clamp-none sm:truncate"
              :class="{ 'line-through text-muted': task.stateCategory === 'Closed' }"
            >
              {{ task.title }}
            </span>
            <UBadge
              v-if="task.id.startsWith('local-') || task.displayKey === '待同步'"
              color="warning"
              variant="subtle"
              size="xs"
              class="shrink-0"
            >
              待同步
            </UBadge>
          </div>

          <!-- 移动端第二行紧凑元数据：编号 + 状态圆点与文字 + 可选项目徽章 + 阻塞标记 -->
          <div class="flex flex-wrap items-center gap-1.5 sm:hidden">
            <span class="font-mono text-xs text-muted tabular-nums">
              {{ task.shortKey || task.displayKey }}
            </span>

            <span class="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-xs/4 bg-elevated text-default">
              <span class="size-1.5 rounded-full shrink-0" :style="{ backgroundColor: task.stateColor }" />
              <span class="truncate">{{ task.stateName }}</span>
            </span>

            <UBadge
              v-if="showProjectBadge"
              color="neutral"
              variant="soft"
              size="xs"
              class="max-w-28"
            >
              {{ task.projectName }}
            </UBadge>

            <UBadge
              v-if="task.unresolvedBlockerCount > 0"
              color="error"
              variant="subtle"
              size="xs"
              class="tabular-nums"
            >
              阻塞 {{ task.unresolvedBlockerCount }}
            </UBadge>
          </div>
        </div>

        <!-- 桌面端右侧元数据区：统一 12px 字号、22px 高度，并通过定宽列对齐消除行间左右晃动 -->
        <div class="hidden sm:flex items-center gap-2 shrink-0">
          <UBadge
            v-if="task.unresolvedBlockerCount > 0"
            color="error"
            variant="subtle"
            size="sm"
            class="tabular-nums"
          >
            阻塞 {{ task.unresolvedBlockerCount }}
          </UBadge>

          <UBadge
            v-if="task.childTotal > 0"
            color="neutral"
            variant="outline"
            size="sm"
            class="inline-flex font-mono tabular-nums"
          >
            {{ task.childDone }}/{{ task.childTotal }}
          </UBadge>

          <UBadge
            v-if="showProjectBadge"
            color="neutral"
            variant="soft"
            size="sm"
            class="hidden md:inline-flex max-w-28"
          >
            {{ task.projectName }}
          </UBadge>

          <span
            class="inline-flex items-center justify-center gap-1.5 rounded px-2 py-0.5 text-xs/4 bg-elevated text-default min-w-[4.75rem]"
          >
            <span class="size-1.5 rounded-full shrink-0" :style="{ backgroundColor: task.stateColor }" />
            <span class="truncate">{{ task.stateName }}</span>
          </span>

          <span class="flex w-5 items-center justify-center shrink-0" :title="`优先级：${PRIORITY_META[task.priority].label}`">
            <UIcon
              :name="PRIORITY_META[task.priority].icon"
              class="size-4"
              :class="{
                'text-error': task.priority === 'Urgent',
                'text-warning': task.priority === 'High',
                'text-info': task.priority === 'Medium',
                'text-muted': task.priority === 'Low' || task.priority === 'None'
              }"
            />
          </span>

          <div class="hidden lg:flex w-24 justify-end shrink-0">
            <UBadge
              v-if="task.assigneeName"
              :color="task.assigneeKind === 'Agent' ? 'primary' : 'neutral'"
              variant="subtle"
              size="sm"
              class="max-w-full"
            >
              {{ task.assigneeName }}
            </UBadge>
            <span v-else class="text-xs text-muted/60 px-1">—</span>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
