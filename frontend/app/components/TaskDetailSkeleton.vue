<script setup lang="ts">
withDefaults(defineProps<{
  backLabel?: string
}>(), {
  backLabel: '返回列表'
})

const emit = defineEmits<{
  back: []
}>()
</script>

<template>
  <div
    class="flex h-full min-h-0 w-full flex-col bg-default"
    aria-busy="true"
  >
    <span class="sr-only" role="status">正在加载任务详情…</span>

    <!-- 顶部安全区栏：与 TaskDetailView 保持一致，加载期间仍可打开侧栏或返回 -->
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
          <USkeleton class="h-4 w-24 rounded motion-reduce:animate-none" />
        </div>

        <div class="flex items-center gap-2 shrink-0">
          <USkeleton class="size-7 rounded-md motion-reduce:animate-none" />
        </div>
      </div>
    </div>

    <!-- 主内容骨架：全宽响应，移动端单列、桌面端双列对齐真实 TaskDetailView -->
    <div class="flex-1 min-h-0 w-full overflow-y-auto pb-safe-4">
      <div class="mx-auto w-full max-w-5xl px-4 py-5 sm:px-6 sm:py-8 lg:px-10 lg:py-10">
        <div class="flex flex-col lg:flex-row lg:items-start gap-8 lg:gap-12 xl:gap-16">
          <!-- 左侧标题、正文、子任务与动态评论占位 -->
          <div class="flex-1 min-w-0 divide-y divide-default/70">
            <div class="pb-7 space-y-5">
              <div class="space-y-2.5">
                <USkeleton class="h-8 w-11/12 rounded-md motion-reduce:animate-none" />
                <USkeleton class="h-8 w-2/3 rounded-md motion-reduce:animate-none" />
              </div>

              <div class="space-y-2.5 pt-2">
                <USkeleton class="h-4 w-full rounded motion-reduce:animate-none" />
                <USkeleton class="h-4 w-11/12 rounded motion-reduce:animate-none" />
                <USkeleton class="h-4 w-5/6 rounded motion-reduce:animate-none" />
                <USkeleton class="h-4 w-3/4 rounded motion-reduce:animate-none" />
                <USkeleton class="h-24 w-full rounded-lg motion-reduce:animate-none" />
              </div>
            </div>

            <div class="py-6 space-y-3">
              <USkeleton class="h-3.5 w-20 rounded motion-reduce:animate-none" />
              <USkeleton class="h-10 w-full rounded-lg motion-reduce:animate-none" />
              <USkeleton class="h-10 w-full rounded-lg motion-reduce:animate-none" />
            </div>

            <div class="py-6 space-y-3">
              <USkeleton class="h-3.5 w-24 rounded motion-reduce:animate-none" />
              <USkeleton class="h-10 w-full rounded-lg motion-reduce:animate-none" />
            </div>

            <div class="pt-6 space-y-3">
              <USkeleton class="h-3.5 w-24 rounded motion-reduce:animate-none" />
              <USkeleton class="h-20 w-full rounded-lg motion-reduce:animate-none" />
              <USkeleton class="h-16 w-full rounded-lg motion-reduce:animate-none" />
            </div>
          </div>

          <!-- 右侧 / 移动端底部属性列占位 -->
          <aside class="w-full lg:w-64 shrink-0 space-y-4 border-t border-default/70 pt-6 lg:border-t-0 lg:pt-1">
            <USkeleton class="h-3.5 w-12 rounded motion-reduce:animate-none" />
            <div class="space-y-3">
              <div v-for="n in 5" :key="n" class="flex items-center gap-3">
                <USkeleton class="h-4 w-14 shrink-0 rounded motion-reduce:animate-none" />
                <USkeleton class="h-7 flex-1 rounded-md motion-reduce:animate-none" />
              </div>
            </div>
          </aside>
        </div>
      </div>
    </div>
  </div>
</template>
