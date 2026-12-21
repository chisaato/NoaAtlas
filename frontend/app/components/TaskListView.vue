<script setup lang="ts">
import { PRIORITY_META, type TaskItem } from '~/types/atlas'

defineProps<{
  tasks: TaskItem[]
  loading?: boolean
  showProjectBadge?: boolean
}>()

const emit = defineEmits<{
  select: [task: TaskItem]
  toggleComplete: [task: TaskItem]
}>()
</script>

<template>
  <div class="rounded-lg border border-default bg-default overflow-hidden">
    <div v-if="loading && tasks.length === 0" class="divide-y divide-default">
      <div v-for="n in 5" :key="n" class="flex items-center gap-3 px-3.5 py-3">
        <USkeleton class="size-4 rounded-full" />
        <USkeleton class="h-4 w-16" />
        <USkeleton class="h-4 flex-1" />
        <USkeleton class="h-5 w-14" />
      </div>
    </div>

    <div v-else-if="tasks.length === 0" class="py-12 text-center text-sm text-muted">
      当前筛选下暂无任务，可在上方直接回车速记一条。
    </div>

    <div v-else class="divide-y divide-default">
      <div
        v-for="task in tasks"
        :key="task.id"
        class="group flex items-center gap-2.5 px-3 py-2.5 hover:bg-elevated/50 transition-colors cursor-pointer"
        @click="emit('select', task)"
      >
        <button
          type="button"
          class="flex size-5 shrink-0 items-center justify-center rounded-full border transition-colors"
          :class="task.stateCategory === 'Closed'
            ? 'border-success bg-success/15 text-success'
            : task.stateCategory === 'Active'
              ? 'border-warning bg-warning/10 text-warning hover:border-success'
              : 'border-muted text-transparent hover:border-primary'"
          :aria-label="task.stateCategory === 'Closed' ? '重新打开任务' : '标记为已完成'"
          @click.stop="emit('toggleComplete', task)"
        >
          <UIcon
            :name="task.stateCategory === 'Closed' ? 'i-lucide-check' : task.stateCategory === 'Active' ? 'i-lucide-play' : 'i-lucide-check'"
            class="size-3"
          />
        </button>

        <span class="shrink-0 font-mono text-xs text-muted w-16 truncate">
          {{ task.displayKey }}
        </span>

        <span v-if="task.emoji" class="shrink-0 text-sm leading-none">{{ task.emoji }}</span>

        <span
          class="min-w-0 flex-1 truncate text-sm text-default"
          :class="{ 'line-through text-muted': task.stateCategory === 'Closed' }"
        >
          {{ task.title }}
        </span>

        <div class="flex items-center gap-1.5 shrink-0">
          <UBadge
            v-if="task.unresolvedBlockerCount > 0"
            color="error"
            variant="subtle"
            size="xs"
          >
            阻塞 {{ task.unresolvedBlockerCount }}
          </UBadge>

          <UBadge
            v-if="task.childTotal > 0"
            color="neutral"
            variant="outline"
            size="xs"
            class="hidden sm:inline-flex font-mono"
          >
            {{ task.childDone }}/{{ task.childTotal }}
          </UBadge>

          <UBadge
            v-if="showProjectBadge"
            color="neutral"
            variant="soft"
            size="xs"
            class="hidden md:inline-flex"
          >
            {{ task.projectName }}
          </UBadge>

          <span
            class="inline-flex items-center gap-1 rounded px-1.5 py-0.5 text-xs bg-elevated text-default"
          >
            <span class="size-1.5 rounded-full" :style="{ backgroundColor: task.stateColor }" />
            <span class="hidden sm:inline">{{ task.stateName }}</span>
          </span>

          <UIcon
            :name="PRIORITY_META[task.priority].icon"
            class="size-3.5 hidden sm:block"
            :class="{
              'text-error': task.priority === 'Urgent',
              'text-warning': task.priority === 'High',
              'text-info': task.priority === 'Medium',
              'text-muted': task.priority === 'Low' || task.priority === 'None'
            }"
          />

          <UBadge
            v-if="task.assigneeName"
            :color="task.assigneeKind === 'Agent' ? 'primary' : 'neutral'"
            variant="subtle"
            size="xs"
            class="hidden lg:inline-flex"
          >
            {{ task.assigneeName }}
          </UBadge>
        </div>
      </div>
    </div>
  </div>
</template>
