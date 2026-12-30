<script setup lang="ts">
import {
  STORAGE_CACHE_PATH,
  STORAGE_INSPECTOR_PATH,
  STORAGE_PATH,
  type ScopedNavGroup,
  type SettingsContentWidth
} from '~/utils/settingsNav'

withDefaults(defineProps<{
  title: string
  subtitle?: string
  contentMaxWidth?: SettingsContentWidth
}>(), {
  subtitle: undefined,
  contentMaxWidth: '5xl'
})

const pwa = usePwa()
const ws = useAtlasWorkspace()
const sync = useOfflineSync()
const inspector = useLocalStorageInspector()

const attentionBadge = computed(() => {
  const draftCount = (inspector.inventory.value?.currentComposerDraft ? 1 : 0)
    + (inspector.inventory.value?.currentTaskDrafts.length ?? 0)
  const total = sync.totalAttentionCount.value + draftCount
  return total > 0 ? total : undefined
})

const navGroups = computed<ScopedNavGroup[]>(() => [
  {
    label: '日常维护',
    items: [
      {
        label: '同步与草稿',
        to: STORAGE_PATH,
        icon: 'i-lucide-refresh-cw',
        exact: true,
        badge: attentionBadge.value
      },
      {
        label: '缓存与清理',
        to: STORAGE_CACHE_PATH,
        icon: 'i-lucide-hard-drive'
      }
    ]
  },
  {
    label: '高级 / 开发者',
    items: [
      {
        label: '开发者检视',
        to: STORAGE_INSPECTOR_PATH,
        icon: 'i-lucide-braces'
      }
    ]
  }
])
</script>

<template>
  <ScopedSettingsLayout
    storage-key="noa-atlas-local-storage-v1"
    :title="title"
    :subtitle="subtitle ?? (ws.activeWorkspace.value ? `当前工作区：${ws.activeWorkspace.value.name}` : '管理当前设备的离线队列、草稿与本地缓存')"
    :nav-groups="navGroups"
    :content-max-width="contentMaxWidth"
  >
    <template #sidebar-identity="{ collapsed }">
      <div class="flex items-center gap-2.5 rounded-lg px-2 py-1.5" :class="collapsed ? 'justify-center px-0' : ''">
        <span class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-primary/12 text-primary ring-1 ring-inset ring-primary/20">
          <UIcon name="i-lucide-database" class="size-4" />
        </span>
        <div v-if="!collapsed" class="min-w-0">
          <div class="truncate text-sm font-semibold text-default leading-tight">
            本地缓存与同步
          </div>
          <div class="flex items-center gap-1.5 text-xs text-muted leading-tight mt-0.5">
            <span
              class="inline-block size-1.5 rounded-full shrink-0"
              :class="pwa.isOnline.value ? 'bg-success' : 'bg-warning'"
            />
            <span class="truncate">{{ pwa.isOnline.value ? '在线' : '离线模式' }}</span>
          </div>
        </div>
      </div>
    </template>

    <template #actions>
      <slot name="actions" />
    </template>

    <slot />
  </ScopedSettingsLayout>
</template>
