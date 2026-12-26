<script setup lang="ts">
import {
  ADMIN_AUTH_PATH,
  ADMIN_INVITES_PATH,
  ADMIN_LINK_TYPES_PATH,
  ADMIN_USERS_PATH,
  type ScopedNavGroup
} from '~/utils/settingsNav'

withDefaults(defineProps<{
  title: string
  subtitle?: string
}>(), {
  subtitle: '实例级治理与全局策略'
})

const ws = useAtlasWorkspace()

const navGroups: ScopedNavGroup[] = [
  {
    label: '实例管理',
    items: [
      { label: '认证与注册策略', to: ADMIN_AUTH_PATH, icon: 'i-lucide-shield-check', exact: true },
      { label: '用户管理', to: ADMIN_USERS_PATH, icon: 'i-lucide-users' },
      { label: '邀请码', to: ADMIN_INVITES_PATH, icon: 'i-lucide-ticket' },
      { label: '任务关联类型', to: ADMIN_LINK_TYPES_PATH, icon: 'i-lucide-git-branch' }
    ]
  }
]

const isAdmin = computed(() => Boolean(ws.meta.value.me?.isInstanceAdmin))
</script>

<template>
  <ScopedSettingsLayout
    storage-key="noa-atlas-admin-v1"
    :title="title"
    :subtitle="subtitle"
    :nav-groups="navGroups"
    content-max-width="5xl"
  >
    <template #sidebar-identity="{ collapsed }">
      <div class="flex items-center gap-2 rounded-lg px-2 py-1.5" :class="collapsed ? 'justify-center px-0' : ''">
        <span class="flex size-7 shrink-0 items-center justify-center rounded-md bg-primary/15 text-primary ring-1 ring-inset ring-primary/20">
          <UIcon name="i-lucide-shield" class="size-4" />
        </span>
        <div v-if="!collapsed" class="min-w-0">
          <div class="truncate text-sm font-semibold text-default leading-tight">超管后台</div>
          <div class="truncate text-xs text-muted leading-tight">实例级管理</div>
        </div>
      </div>
    </template>

    <template v-if="isAdmin" #actions>
      <slot name="actions" />
    </template>

    <div v-if="!ws.meta.value.loaded" class="space-y-4">
      <USkeleton class="h-32 w-full rounded-xl" />
      <USkeleton class="h-48 w-full rounded-xl" />
    </div>

    <div
      v-else-if="!isAdmin"
      class="rounded-xl border border-error/40 bg-error/10 p-8 text-center space-y-3"
    >
      <UIcon name="i-lucide-shield-off" class="mx-auto size-9 text-error" />
      <h2 class="text-base font-semibold text-default">无权访问超管后台</h2>
      <p class="text-xs text-muted">此区域仅对实例级超级管理员开放。</p>
      <UButton size="sm" color="neutral" variant="soft" label="返回工作台" to="/" />
    </div>

    <slot v-else />
  </ScopedSettingsLayout>
</template>
