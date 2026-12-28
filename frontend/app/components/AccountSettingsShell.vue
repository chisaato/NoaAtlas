<script setup lang="ts">
import {
  SETTINGS_ACCOUNT_APPEARANCE_PATH,
  SETTINGS_ACCOUNT_PATH,
  SETTINGS_ACCOUNT_SESSIONS_PATH,
  SETTINGS_ACCOUNT_TOKENS_PATH,
  type ScopedNavGroup,
  type SettingsContentWidth
} from '~/utils/settingsNav'

withDefaults(defineProps<{
  title: string
  subtitle?: string
  contentMaxWidth?: SettingsContentWidth
}>(), {
  subtitle: undefined,
  contentMaxWidth: '4xl'
})

const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const loggingOut = ref(false)

const me = computed(() => ws.meta.value.me)
const displayName = computed(() => me.value?.displayName || me.value?.username || '个人账号')
const avatarInitial = computed(() => {
  const raw = (me.value?.displayName || me.value?.username || '').trim()
  return raw ? Array.from(raw)[0]!.toUpperCase() : 'U'
})

const navGroups: ScopedNavGroup[] = [
  {
    label: '个人账号',
    items: [
      { label: '登录与安全', to: SETTINGS_ACCOUNT_PATH, icon: 'i-lucide-key-round', exact: true },
      { label: '外观与主题', to: SETTINGS_ACCOUNT_APPEARANCE_PATH, icon: 'i-lucide-palette' },
      { label: '活跃会话', to: SETTINGS_ACCOUNT_SESSIONS_PATH, icon: 'i-lucide-laptop' },
      { label: '访问令牌', to: SETTINGS_ACCOUNT_TOKENS_PATH, icon: 'i-lucide-terminal' }
    ]
  }
]

async function handleLogout() {
  if (loggingOut.value) return
  loggingOut.value = true
  try {
    await api.logout()
  } finally {
    loggingOut.value = false
    await router.replace('/login')
  }
}
</script>

<template>
  <ScopedSettingsLayout
    storage-key="noa-atlas-account-settings-v1"
    :title="title"
    :subtitle="subtitle ?? (me?.username ? `@${me.username}` : undefined)"
    :nav-groups="navGroups"
    :content-max-width="contentMaxWidth"
  >
    <template #sidebar-identity="{ collapsed }">
      <div class="flex items-center gap-2 rounded-lg px-2 py-1.5" :class="collapsed ? 'justify-center px-0' : ''">
        <span class="flex size-8 shrink-0 items-center justify-center rounded-full bg-primary/12 text-xs font-semibold text-primary ring-1 ring-inset ring-primary/20">
          {{ avatarInitial }}
        </span>
        <div v-if="!collapsed" class="min-w-0">
          <div class="truncate text-sm font-semibold text-default leading-tight">{{ displayName }}</div>
          <div v-if="me?.username" class="truncate text-xs text-muted leading-tight">@{{ me.username }}</div>
        </div>
      </div>
    </template>

    <template #actions>
      <slot name="actions" />
      <UButton
        size="xs"
        color="neutral"
        variant="ghost"
        icon="i-lucide-log-out"
        aria-label="退出登录"
        :loading="loggingOut"
        @click="handleLogout"
      >
        <span class="hidden sm:inline">退出登录</span>
      </UButton>
    </template>

    <slot />
  </ScopedSettingsLayout>
</template>
