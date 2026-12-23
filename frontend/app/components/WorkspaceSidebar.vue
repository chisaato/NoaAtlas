<script setup lang="ts">
import type {
  CycleItem,
  PrincipalContext,
  PrincipalItem,
  ProjectItem,
  SavedViewItem
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'

const props = defineProps<{
  me: PrincipalContext | null
  principals: PrincipalItem[]
  formalProjects: Array<ProjectItem & { depth: number }>
  implicitProjects: ProjectItem[]
  cycles: CycleItem[]
  savedViews: SavedViewItem[]
  scopeKind: ScopeKind
  scopeId?: string
  activeViewId?: string
  inDetailPage?: boolean
}>()

const emit = defineEmits<{
  selectScope: [kind: ScopeKind, id: string]
  openIssues: []
  toggleView: [view: SavedViewItem]
  deleteView: [view: SavedViewItem]
  openCreateTask: []
  openCreateProject: []
  openEditProject: [project: ProjectItem]
  openCreateCycle: []
  openCreateView: []
  switchPrincipal: [principalId: string]
}>()

const colorMode = useColorMode()

// 已保存视图二次确认删除状态
const pendingDeleteViewId = ref<string | null>(null)
let pendingTimer: ReturnType<typeof setTimeout> | null = null

watch(pendingDeleteViewId, (id) => {
  if (pendingTimer) clearTimeout(pendingTimer)
  pendingTimer = null
  if (!id) return
  pendingTimer = setTimeout(() => {
    pendingDeleteViewId.value = null
  }, 5000)
})

onUnmounted(() => {
  if (pendingTimer) clearTimeout(pendingTimer)
})

function confirmDelete(view: SavedViewItem) {
  pendingDeleteViewId.value = null
  emit('deleteView', view)
}

const principalSwitchItems = computed(() =>
  props.principals
    .filter(p => p.type === 'User')
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
)
</script>

<template>
  <UDashboardSidebar
    collapsible
    resizable
    :default-size="14.5"
    :min-size="12"
    :max-size="21"
    :ui="{ header: 'h-12 px-3', body: 'px-2.5 py-3 overflow-x-hidden', footer: 'p-2.5' }"
  >
    <template #header="{ collapsed }">
      <div class="flex w-full items-center justify-between gap-1.5">
        <div class="flex items-center gap-2 min-w-0">
          <div class="flex size-6 shrink-0 items-center justify-center rounded-md bg-primary text-white font-semibold text-xs">
            NA
          </div>
          <span v-if="!collapsed" class="truncate text-sm font-semibold text-default">
            Noa.Atlas
          </span>
        </div>

        <div v-if="!collapsed" class="flex items-center gap-0.5 shrink-0">
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-square-pen"
            aria-label="新建任务"
            @click="emit('openCreateTask')"
          />

          <ClientOnly>
            <UButton
              size="sm"
              color="neutral"
              variant="ghost"
              :icon="colorMode.value === 'dark' ? 'i-lucide-sun' : 'i-lucide-moon'"
              aria-label="切换明暗主题"
              @click="colorMode.preference = colorMode.value === 'dark' ? 'light' : 'dark'"
            />
            <template #fallback>
              <UButton
                size="sm"
                color="neutral"
                variant="ghost"
                icon="i-lucide-moon"
                disabled
                aria-hidden="true"
                class="opacity-0 pointer-events-none"
              />
            </template>
          </ClientOnly>
        </div>
      </div>
    </template>

    <template #default="{ collapsed }">
      <div class="space-y-4">
        <!-- 当前范围的任务列表入口：点进去默认列表模式 -->
        <div class="space-y-0.5">
          <UButton
            block
            size="sm"
            :color="!inDetailPage ? 'primary' : 'neutral'"
            :variant="!inDetailPage ? 'soft' : 'ghost'"
            icon="i-lucide-circle-dot"
            :label="collapsed ? undefined : 'Issues'"
            class="justify-start text-[13px]"
            @click="emit('openIssues')"
          />
        </div>

        <!-- 项目树（范围层：保持项目与项目之间的自然隔离） -->
        <div v-if="!collapsed" class="space-y-0.5">
          <div class="flex items-center justify-between px-2 py-0.5">
            <span class="text-xs font-medium text-muted">Projects</span>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-plus"
              aria-label="新建项目"
              @click="emit('openCreateProject')"
            />
          </div>

          <div v-for="proj in formalProjects" :key="proj.id" class="group relative flex items-center min-w-0">
            <UButton
              block
              size="sm"
              :color="scopeKind === 'project' && scopeId === proj.id ? 'primary' : 'neutral'"
              :variant="scopeKind === 'project' && scopeId === proj.id ? 'soft' : 'ghost'"
              class="min-w-0 flex-1 justify-start text-[13px]"
              :style="{ paddingLeft: `${10 + proj.depth * 10}px` }"
              @click="emit('selectScope', 'project', proj.id)"
            >
              <UIcon
                :name="proj.depth > 0 ? 'i-lucide-corner-down-right' : 'i-lucide-box'"
                class="size-4 shrink-0 text-muted"
              />
              <span class="truncate">{{ proj.keyPrefix ? `${proj.keyPrefix} · ` : '' }}{{ proj.name }}</span>
              <span class="ml-auto font-mono text-xs text-muted tabular-nums group-hover:opacity-0 transition-opacity">{{ proj.taskCount }}</span>
            </UButton>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-sliders-horizontal"
              class="absolute right-1 opacity-0 group-hover:opacity-100 focus-visible:opacity-100 transition-opacity"
              aria-label="项目设置"
              @click.stop="emit('openEditProject', proj)"
            />
          </div>

          <div v-if="implicitProjects.length > 0" class="pt-2.5 space-y-0.5">
            <div class="px-2 py-0.5 text-xs font-medium text-muted">
              速记本
            </div>
            <div v-for="proj in implicitProjects" :key="proj.id" class="group relative flex items-center min-w-0">
              <UButton
                block
                size="sm"
                :color="scopeKind === 'project' && scopeId === proj.id ? 'primary' : 'neutral'"
                :variant="scopeKind === 'project' && scopeId === proj.id ? 'soft' : 'ghost'"
                class="min-w-0 flex-1 justify-start text-[13px]"
                @click="emit('selectScope', 'project', proj.id)"
              >
                <UIcon name="i-lucide-notebook-pen" class="size-4 shrink-0 text-muted" />
                <span class="truncate">{{ proj.name }}</span>
                <span class="ml-auto font-mono text-xs text-muted tabular-nums group-hover:opacity-0 transition-opacity">{{ proj.taskCount }}</span>
              </UButton>
              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-sliders-horizontal"
                class="absolute right-1 opacity-0 group-hover:opacity-100 focus-visible:opacity-100 transition-opacity"
                aria-label="速记本设置"
                @click.stop="emit('openEditProject', proj)"
              />
            </div>
          </div>
        </div>

        <!-- Cycles（范围层：由用户主动跨项目挑选任务的周期拼盘） -->
        <div v-if="!collapsed" class="space-y-0.5">
          <div class="flex items-center justify-between px-2 py-0.5">
            <span class="text-xs font-medium text-muted">Cycles</span>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-plus"
              aria-label="新建 Cycle"
              @click="emit('openCreateCycle')"
            />
          </div>

          <p v-if="cycles.length === 0" class="px-2 py-1 text-xs text-muted">
            暂无周期
          </p>

          <UButton
            v-for="c in cycles"
            :key="c.id"
            block
            size="sm"
            :color="scopeKind === 'cycle' && scopeId === c.id ? 'primary' : 'neutral'"
            :variant="scopeKind === 'cycle' && scopeId === c.id ? 'soft' : 'ghost'"
            class="justify-start text-[13px]"
            @click="emit('selectScope', 'cycle', c.id)"
          >
            <UIcon name="i-lucide-orbit" class="size-4 shrink-0 text-muted" />
            <span class="truncate">{{ c.name }}</span>
            <span class="ml-auto font-mono text-xs text-muted tabular-nums">{{ c.closedCount }}/{{ c.taskCount }}</span>
          </UButton>
        </div>

        <!-- Views（过滤层：命名过滤器，叠加到当前范围上而不绑死展示形态） -->
        <div v-if="!collapsed" class="space-y-0.5">
          <div class="flex items-center justify-between px-2 py-0.5">
            <span class="text-xs font-medium text-muted">Views</span>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-plus"
              aria-label="新建视图过滤器"
              @click="emit('openCreateView')"
            />
          </div>

          <p v-if="savedViews.length === 0" class="px-2 py-1 text-xs text-muted">
            按需创建过滤器
          </p>

          <div v-for="v in savedViews" :key="v.id" class="group relative flex items-center min-w-0">
            <UButton
              block
              size="sm"
              :color="activeViewId === v.id ? 'primary' : 'neutral'"
              :variant="activeViewId === v.id ? 'soft' : 'ghost'"
              icon="i-lucide-filter"
              :label="v.name"
              class="min-w-0 flex-1 justify-start text-[13px] pr-7"
              @click="emit('toggleView', v)"
            />

            <UButton
              v-if="pendingDeleteViewId === v.id"
              size="xs"
              color="error"
              variant="soft"
              label="确认"
              class="absolute right-1 shrink-0"
              :aria-label="`确认删除视图 ${v.name}`"
              @click.stop="confirmDelete(v)"
            />
            <UButton
              v-else
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-trash-2"
              class="absolute right-1 shrink-0 opacity-0 group-hover:opacity-100 focus-visible:opacity-100 transition-opacity"
              :aria-label="`删除视图 ${v.name}`"
              @click.stop="pendingDeleteViewId = v.id"
            />
          </div>
        </div>
      </div>
    </template>

    <template #footer="{ collapsed }">
      <div v-if="!collapsed && me" class="space-y-1.5">
        <div class="flex items-center justify-between gap-2 px-1">
          <div class="min-w-0">
            <div class="truncate text-xs font-medium text-default">{{ me.displayName }}</div>
            <div class="truncate text-[11px] text-muted">{{ me.username || me.authMethod }}</div>
          </div>
          <UBadge v-if="me.isInstanceAdmin" size="xs" color="primary" variant="soft" label="超管" />
        </div>

        <div class="flex flex-wrap gap-1">
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-user-cog"
            label="账号与安全"
            class="flex-1 justify-start"
            to="/settings/account"
          />
          <UButton
            v-if="me.isInstanceAdmin"
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-shield"
            label="超管后台"
            class="flex-1 justify-start"
            to="/admin"
          />
        </div>

        <USelect
          v-if="principals.length > 0 && me.authMethod === 'dev_mock'"
          :model-value="me.principalId"
          :items="principalSwitchItems"
          size="xs"
          class="w-full"
          aria-label="切换 DevMock 身份视角"
          @update:model-value="emit('switchPrincipal', $event)"
        />
      </div>
    </template>
  </UDashboardSidebar>
</template>
