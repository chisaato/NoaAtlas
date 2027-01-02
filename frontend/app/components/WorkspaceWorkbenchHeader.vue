<script setup lang="ts">
defineProps<{
  currentHeading: string
  loading: boolean
  hasExplicitScope: boolean
  cycleProgress: number
  headerCountText: string
}>()

const searchText = defineModel<string>('searchText', { required: true })
const mobileSearchOpen = defineModel<boolean>('mobileSearchOpen', { required: true })
const showJqlEditor = defineModel<boolean>('showJqlEditor', { required: true })
const jqlInput = defineModel<string>('jqlInput', { required: true })

const mobileSearchInputRef = ref<{ inputRef?: HTMLInputElement | null } | null>(null)
const ws = useAtlasWorkspace()

const emit = defineEmits<{
  openCreateTask: []
  refresh: []
  openCycleTasks: []
  openCreateView: []
  applyJql: []
}>()

function toggleMobileSearch() {
  mobileSearchOpen.value = !mobileSearchOpen.value
  if (mobileSearchOpen.value) {
    void nextTick(() => {
      mobileSearchInputRef.value?.inputRef?.focus()
    })
  }
}
</script>

<template>
  <div>
    <div class="pt-safe">
      <UDashboardNavbar
        :title="currentHeading"
        :toggle="false"
        :ui="{ root: 'h-12 px-3 sm:px-4', left: 'min-w-0 flex-1', title: 'min-w-0 truncate text-sm font-semibold' }"
      >
        <template #leading>
          <UDashboardSidebarToggle class="lg:hidden" />
          <UDashboardSidebarCollapse class="hidden lg:flex" />
        </template>

        <template #right>
          <div class="flex items-center gap-1.5 sm:gap-2">
            <UButton
              size="sm"
              :color="mobileSearchOpen || searchText.trim() ? 'primary' : 'neutral'"
              :variant="mobileSearchOpen || searchText.trim() ? 'soft' : 'ghost'"
              icon="i-lucide-search"
              aria-label="搜索任务"
              class="sm:hidden"
              @click="toggleMobileSearch"
            />

            <UInput
              v-model="searchText"
              icon="i-lucide-search"
              size="sm"
              placeholder="搜索编号或关键词"
              class="hidden sm:block w-52"
            />

            <div class="hidden md:flex items-center rounded-md border border-default bg-elevated/40 p-0.5">
              <UButton
                size="sm"
                :color="ws.displayMode.value === 'list' ? 'primary' : 'neutral'"
                :variant="ws.displayMode.value === 'list' ? 'soft' : 'ghost'"
                icon="i-lucide-list"
                label="列表"
                @click="ws.displayMode.value = 'list'"
              />
              <UButton
                size="sm"
                :color="ws.displayMode.value === 'board' ? 'primary' : 'neutral'"
                :variant="ws.displayMode.value === 'board' ? 'soft' : 'ghost'"
                icon="i-lucide-kanban"
                label="看板"
                @click="ws.displayMode.value = 'board'"
              />
              <UButton
                size="sm"
                :color="ws.displayMode.value === 'starmap' ? 'primary' : 'neutral'"
                :variant="ws.displayMode.value === 'starmap' ? 'soft' : 'ghost'"
                icon="i-lucide-sparkles"
                label="星图"
                @click="ws.displayMode.value = 'starmap'"
              />
            </div>

            <UButton
              size="sm"
              color="primary"
              icon="i-lucide-plus"
              aria-label="新建任务 (快捷键 C)"
              :disabled="!hasExplicitScope"
              @click="emit('openCreateTask')"
            >
              <span class="hidden sm:inline">新建任务</span>
              <UKbd value="C" size="sm" class="hidden sm:inline-flex ml-0.5 opacity-85" />
            </UButton>

            <UButton
              size="sm"
              color="neutral"
              variant="ghost"
              icon="i-lucide-refresh-cw"
              :loading="loading"
              aria-label="刷新任务列表"
              @click="emit('refresh')"
            />
          </div>
        </template>
      </UDashboardNavbar>
    </div>

    <div
      v-if="mobileSearchOpen"
      class="sm:hidden flex items-center gap-1.5 border-b border-default bg-default px-3 py-2"
    >
      <UInput
        ref="mobileSearchInputRef"
        v-model="searchText"
        icon="i-lucide-search"
        size="sm"
        placeholder="搜索编号或关键词"
        :ui="{ base: 'text-base sm:text-sm' }"
        class="min-w-0 flex-1"
      />
      <UButton
        v-if="searchText"
        size="sm"
        color="neutral"
        variant="ghost"
        icon="i-lucide-x"
        aria-label="清空搜索"
        @click="searchText = ''"
      />
      <UButton
        size="sm"
        color="neutral"
        variant="ghost"
        label="收起"
        aria-label="收起搜索栏"
        @click="mobileSearchOpen = false"
      />
    </div>

    <div
      v-if="hasExplicitScope"
      class="flex flex-wrap items-center justify-between gap-2 border-b border-default bg-elevated/25 px-3 py-1.5 sm:px-4 sm:py-2"
    >
      <div class="flex flex-wrap items-center gap-1.5 min-w-0">
        <template v-if="ws.activeCycle.value">
          <UBadge :color="ws.activeCycle.value.isActive ? 'success' : 'neutral'" variant="subtle" size="sm">
            {{ ws.activeCycle.value.isActive ? '进行中 Cycle' : '规划中 Cycle' }}
          </UBadge>
          <div class="flex items-center gap-1.5 px-1">
            <div class="h-1.5 w-14 sm:w-20 rounded-full bg-elevated overflow-hidden">
              <div class="h-full bg-primary transition-all" :style="{ width: `${cycleProgress}%` }" />
            </div>
            <span class="font-mono text-xs text-muted tabular-nums">
              {{ ws.activeCycle.value.closedCount }}/{{ ws.activeCycle.value.taskCount }}
            </span>
          </div>
          <UButton
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-list-plus"
            label="管理任务"
            @click="emit('openCycleTasks')"
          />
          <div class="hidden sm:block h-4 w-px bg-default mx-0.5" />
        </template>

        <UButton
          size="xs"
          :color="ws.quickFilter.value === 'active' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
          :variant="ws.quickFilter.value === 'active' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
          label="进行中"
          class="rounded-full px-2.5"
          @click="ws.setQuickFilter('active')"
        />
        <UButton
          size="xs"
          :color="ws.quickFilter.value === 'open' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
          :variant="ws.quickFilter.value === 'open' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
          label="待处理"
          class="rounded-full px-2.5"
          @click="ws.setQuickFilter('open')"
        />
        <UButton
          size="xs"
          :color="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'primary' : 'neutral'"
          :variant="ws.quickFilter.value === 'all' && !ws.activeView.value && !ws.appliedJql.value ? 'soft' : 'ghost'"
          label="全部"
          class="rounded-full px-2.5"
          @click="ws.setQuickFilter('all')"
        />
        <UButton
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-layers"
          aria-label="新建视图过滤器"
          title="新建视图过滤器"
          @click="emit('openCreateView')"
        />

        <UBadge
          v-if="ws.readyOnly.value"
          color="primary"
          variant="soft"
          size="sm"
          class="gap-1"
        >
          <UIcon name="i-lucide-zap" class="size-3" />
          <span>可推进 Ready</span>
          <button
            type="button"
            class="shrink-0 hover:text-default"
            aria-label="取消可推进筛选"
            @click="ws.readyOnly.value = false"
          >
            <UIcon name="i-lucide-x" class="size-3" />
          </button>
        </UBadge>

        <UBadge
          v-if="ws.activeView.value"
          color="primary"
          variant="soft"
          size="sm"
          class="gap-1 max-w-48"
        >
          <span class="truncate">{{ ws.activeView.value.name }}</span>
          <button
            type="button"
            class="shrink-0 hover:text-default"
            aria-label="取消视图过滤"
            @click="ws.clearJqlOrViewFilter()"
          >
            <UIcon name="i-lucide-x" class="size-3" />
          </button>
        </UBadge>

        <UBadge
          v-else-if="ws.appliedJql.value"
          color="primary"
          variant="soft"
          size="sm"
          class="gap-1 font-mono max-w-56"
        >
          <span class="truncate">JQL: {{ ws.appliedJql.value }}</span>
          <button
            type="button"
            class="shrink-0 hover:text-default"
            aria-label="清空 JQL"
            @click="ws.clearJqlOrViewFilter()"
          >
            <UIcon name="i-lucide-x" class="size-3" />
          </button>
        </UBadge>
      </div>

      <div class="flex items-center gap-1.5 sm:gap-2 shrink-0">
        <WorkspaceLabelFilter />
        <UButton
          size="xs"
          :color="showJqlEditor || ws.appliedJql.value || ws.readyOnly.value ? 'primary' : 'neutral'"
          :variant="showJqlEditor || ws.appliedJql.value || ws.readyOnly.value ? 'soft' : 'ghost'"
          icon="i-lucide-filter"
          aria-label="高级筛选与 JQL"
          @click="showJqlEditor = !showJqlEditor"
        >
          <span class="hidden sm:inline">筛选 / JQL</span>
        </UButton>
        <UButton
          v-if="ws.appliedJql.value && !ws.activeView.value"
          size="xs"
          color="primary"
          variant="soft"
          icon="i-lucide-bookmark-plus"
          label="存为 View"
          class="hidden sm:inline-flex"
          @click="emit('openCreateView')"
        />
        <span class="font-mono text-xs text-muted tabular-nums">
          {{ headerCountText }}
        </span>
      </div>
    </div>

    <div
      v-if="hasExplicitScope && showJqlEditor"
      class="border-b border-default bg-default px-3 py-2.5 sm:px-4"
    >
      <form class="flex flex-col gap-2.5 sm:flex-row sm:items-center" @submit.prevent="emit('applyJql')">
        <UInput
          v-model="jqlInput"
          icon="i-lucide-terminal"
          size="sm"
          placeholder="JQL 过滤，如: category != Closed AND priority in (Urgent, High)"
          :ui="{ base: 'text-base sm:text-sm font-mono' }"
          class="min-w-0 flex-1 max-w-2xl"
        />
        <div class="flex flex-wrap items-center gap-2 shrink-0">
          <UCheckbox
            v-model="ws.readyOnly.value"
            label="仅看可推进（未被阻塞）"
            size="sm"
          />
          <UButton type="submit" size="xs" color="neutral" variant="soft" label="应用" />
          <UButton
            v-if="ws.appliedJql.value || ws.readyOnly.value || ws.selectedLabelIds.value.length > 0"
            size="xs"
            color="neutral"
            variant="ghost"
            label="清空"
            @click="ws.clearFilter()"
          />
          <UButton
            size="xs"
            color="primary"
            variant="ghost"
            icon="i-lucide-bookmark-plus"
            label="存为 View"
            @click="emit('openCreateView')"
          />
        </div>
      </form>
    </div>
  </div>
</template>
