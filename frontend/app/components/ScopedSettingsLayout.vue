<script setup lang="ts">
import type { ScopedNavGroup, ScopedNavItem } from '~/utils/settingsNav'

const props = withDefaults(defineProps<{
  storageKey: string
  title: string
  subtitle?: string
  backTo?: string
  backLabel?: string
  navGroups: ScopedNavGroup[]
  contentMaxWidth?: '3xl' | '4xl' | '5xl'
}>(), {
  subtitle: undefined,
  backTo: '/',
  backLabel: '返回工作台',
  contentMaxWidth: '3xl'
})

const route = useRoute()
const router = useRouter()
const ws = useAtlasWorkspace()
const toast = useToast()

const sidebarOpen = ref(false)

function closeMobileDrawer() {
  sidebarOpen.value = false
}

watch(() => route.fullPath, () => {
  closeMobileDrawer()
})

async function ensureMetadata() {
  if (ws.meta.value.loaded) return
  try {
    await ws.refreshMetadata()
  } catch (err) {
    if (err instanceof Error && 'status' in err && (err as { status: number }).status === 401) {
      await router.replace(`/login?redirect=${encodeURIComponent(route.fullPath)}`)
      return
    }
    toast.add({
      title: '加载上下文失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

onMounted(() => {
  void ensureMetadata()
})

const flatNavItems = computed<ScopedNavItem[]>(() =>
  props.navGroups.flatMap(group => group.items)
)

const containerWidthClass = computed(() => {
  if (props.contentMaxWidth === '5xl') return 'max-w-5xl'
  if (props.contentMaxWidth === '4xl') return 'max-w-4xl'
  return 'max-w-3xl'
})

function isNavItemActive(item: ScopedNavItem): boolean {
  const current = route.path.replace(/\/+$/, '') || '/'
  const target = item.to.replace(/\/+$/, '') || '/'
  if (item.exact) return current === target
  return current === target || current.startsWith(`${target}/`)
}
</script>

<template>
  <UDashboardGroup :storage-key="props.storageKey" unit="rem">
    <UDashboardSidebar
      v-model:open="sidebarOpen"
      collapsible
      resizable
      :default-size="14.5"
      :min-size="12"
      :max-size="21"
      :ui="{ header: 'min-h-12 pt-safe px-3', body: 'px-2.5 py-3 overflow-x-hidden', footer: 'p-2.5 pb-safe' }"
    >
      <template #header="{ collapsed }">
        <div class="flex w-full items-center" :class="collapsed ? 'justify-center' : 'justify-start'">
          <UButton
            :to="props.backTo"
            color="neutral"
            variant="ghost"
            size="sm"
            icon="i-lucide-arrow-left"
            :label="collapsed ? undefined : props.backLabel"
            :aria-label="collapsed ? props.backLabel : undefined"
            class="min-h-9"
            :class="collapsed ? 'justify-center' : 'w-full justify-start'"
            @click="closeMobileDrawer"
          />
        </div>
      </template>

      <template #default="{ collapsed }">
        <div class="space-y-5">
          <div v-if="$slots['sidebar-identity']">
            <slot name="sidebar-identity" :collapsed="collapsed" />
          </div>

          <div
            v-for="(group, gIdx) in props.navGroups"
            :key="group.label ?? gIdx"
            class="space-y-0.5"
          >
            <div v-if="group.label && !collapsed" class="px-2 pb-1 text-xs font-medium text-muted">
              {{ group.label }}
            </div>
            <UButton
              v-for="item in group.items"
              :key="item.to"
              block
              size="sm"
              :to="item.to"
              :color="isNavItemActive(item) ? 'primary' : 'neutral'"
              :variant="isNavItemActive(item) ? 'soft' : 'ghost'"
              :icon="item.icon"
              :aria-label="collapsed ? item.label : undefined"
              class="min-h-9"
              :class="collapsed ? 'justify-center' : 'justify-start text-[13px]'"
              @click="closeMobileDrawer"
            >
              <template v-if="!collapsed">
                <span class="truncate">{{ item.label }}</span>
                <span
                  v-if="item.badge !== undefined && item.badge !== null"
                  class="ml-auto font-mono text-xs text-muted tabular-nums"
                >
                  {{ item.badge }}
                </span>
              </template>
            </UButton>
          </div>
        </div>
      </template>

      <template v-if="$slots['sidebar-footer']" #footer="{ collapsed }">
        <slot name="sidebar-footer" :collapsed="collapsed" />
      </template>
    </UDashboardSidebar>

    <UDashboardPanel :ui="{ body: 'p-0 flex flex-col min-h-0' }">
      <template #body>
        <header class="sticky top-0 z-10 shrink-0 border-b border-default bg-default/90 pt-safe backdrop-blur-sm">
          <div class="flex h-12 items-center justify-between gap-2 px-3 sm:px-5">
            <div class="flex min-w-0 items-center gap-2">
              <UDashboardSidebarToggle class="lg:hidden shrink-0" />
              <UDashboardSidebarCollapse class="hidden lg:flex shrink-0" />
              <div class="min-w-0">
                <h1 class="truncate text-sm font-semibold text-default leading-tight">
                  {{ props.title }}
                </h1>
                <p v-if="props.subtitle" class="truncate text-xs text-muted leading-tight">
                  {{ props.subtitle }}
                </p>
              </div>
            </div>
            <div class="flex shrink-0 items-center gap-1.5 sm:gap-2">
              <slot name="actions" />
            </div>
          </div>
        </header>

        <div class="flex-1 min-h-0 overflow-y-auto pb-safe-4">
          <div class="mx-auto w-full space-y-6 px-4 py-6 sm:px-6 sm:py-8" :class="containerWidthClass">
            <!-- 移动端快捷横向子导航 -->
            <nav
              v-if="flatNavItems.length > 1"
              class="flex items-center gap-1 overflow-x-auto rounded-lg border border-default bg-elevated/40 p-1 lg:hidden"
              aria-label="设置分区导航"
            >
              <UButton
                v-for="item in flatNavItems"
                :key="item.to"
                :to="item.to"
                size="xs"
                :icon="item.icon"
                :color="isNavItemActive(item) ? 'primary' : 'neutral'"
                :variant="isNavItemActive(item) ? 'soft' : 'ghost'"
                :label="item.label"
                class="min-h-9 shrink-0 justify-center whitespace-nowrap"
              />
            </nav>

            <slot />
          </div>
        </div>
      </template>
    </UDashboardPanel>
  </UDashboardGroup>
</template>
