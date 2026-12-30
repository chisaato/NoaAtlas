<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import type { TaskDetail } from '~/types/atlas'
import { isLocalTaskId } from '~/utils/offlineOutbox'

const props = withDefaults(defineProps<{
  task: TaskDetail
  backLabel: string
  saveState?: 'idle' | 'saving' | 'saved' | 'error'
  moreMenuItems: DropdownMenuItem[][]
}>(), {
  saveState: 'idle'
})

const emit = defineEmits<{
  back: []
  copyLink: []
  openStarMap: []
}>()

const saveStatusText = computed(() => {
  if (props.saveState === 'saving') return '保存中…'
  if (props.saveState === 'saved') return '已保存'
  if (props.saveState === 'error') return '保存失败'
  return ''
})
</script>

<template>
  <!-- 顶部面包屑与轻量操作栏（右上角仅保留保存态提示与更多菜单） -->
  <div class="sticky top-0 z-10 shrink-0 border-b border-default bg-default/90 pt-safe backdrop-blur-sm">
    <div class="flex h-12 items-center justify-between gap-2 px-3 sm:gap-3 sm:px-4">
      <div class="flex items-center gap-1.5 sm:gap-2 min-w-0">
        <UDashboardSidebarToggle class="lg:hidden shrink-0" />
        <UDashboardSidebarCollapse class="hidden lg:flex shrink-0" />
        <UButton
          size="sm"
          color="neutral"
          variant="ghost"
          icon="i-lucide-arrow-left"
          :aria-label="backLabel"
          class="shrink-0"
          @click="emit('back')"
        >
          <span class="hidden sm:inline max-w-36 truncate">{{ backLabel }}</span>
        </UButton>
        <span class="text-sm text-muted shrink-0">/</span>
        <div class="flex items-center gap-1 min-w-0">
          <span class="font-mono text-sm text-muted truncate tabular-nums">
            {{ isLocalTaskId(task.id) ? '待同步' : `#${task.number}` }}
          </span>
          <UBadge
            v-if="isLocalTaskId(task.id)"
            color="warning"
            variant="subtle"
            size="xs"
            class="shrink-0"
          >
            本地暂存
          </UBadge>
          <span v-if="task.shortKey" class="font-mono text-sm font-semibold text-primary truncate">
            {{ task.shortKey }}
          </span>
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-link"
            aria-label="复制任务链接"
            class="shrink-0 text-muted hover:text-default"
            @click="emit('copyLink')"
          />
          <UButton
            v-if="!isLocalTaskId(task.id)"
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-orbit"
            aria-label="关联星图"
            class="shrink-0 text-muted hover:text-default"
            @click="emit('openStarMap')"
          />
        </div>
        <UBadge
          v-if="task.aliases.length > 1"
          color="neutral"
          variant="outline"
          size="sm"
          class="hidden md:inline-flex shrink-0 font-mono"
        >
          别名 {{ task.aliases.join(', ') }}
        </UBadge>
      </div>

      <div class="flex items-center gap-2 shrink-0">
        <span
          v-if="saveStatusText"
          class="text-xs tabular-nums transition-opacity"
          :class="saveState === 'error' ? 'text-error' : 'text-muted'"
        >
          {{ saveStatusText }}
        </span>

        <UDropdownMenu :items="moreMenuItems" :content="{ align: 'end' }">
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-ellipsis"
            aria-label="更多操作"
          />
        </UDropdownMenu>
      </div>
    </div>
  </div>
</template>
