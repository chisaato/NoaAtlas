<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { WORKSPACE_ROLE_META, type WorkspaceRole } from '~/types/atlas'
import {
  getWorkspaceSettingsNavPath,
  type ScopedNavGroup,
  type SettingsContentWidth
} from '~/utils/settingsNav'
import { getWorkspaceSettingsPath, type WorkspaceSettingsSubPage } from '~/utils/workspaceRoutes'
import { ATLAS_PERMISSIONS, hasWorkspacePermission } from '~/composables/usePermissions'

withDefaults(defineProps<{
  title: string
  subtitle?: string
  contentMaxWidth?: SettingsContentWidth
}>(), {
  subtitle: undefined,
  contentMaxWidth: '7xl'
})

const route = useRoute()
const ws = useAtlasWorkspace()
const toast = useToast()
const switchingWorkspace = ref(false)

const activeWorkspace = computed(() => ws.activeWorkspace.value)
const isGuestWorkspace = computed(() => activeWorkspace.value?.myRole === 'Guest')
const workspaceName = computed(() => activeWorkspace.value?.name?.trim() || 'Noa.Atlas')

const workspaceInitial = computed(() => getDisplayInitial(activeWorkspace.value?.name, 'NA'))

type WorkspaceSwitchMenuItem = Omit<DropdownMenuItem, 'slot'> & {
  slot: 'workspace'
  workspaceRole: WorkspaceRole
}

const workspaceMenuItems = computed<WorkspaceSwitchMenuItem[][]>(() => {
  const items: WorkspaceSwitchMenuItem[] = ws.meta.value.workspaces.map((item) => {
    const isCurrent = item.id === activeWorkspace.value?.id
    return {
      label: item.name,
      icon: isCurrent ? 'i-lucide-check' : 'i-lucide-building-2',
      slot: 'workspace',
      workspaceRole: item.myRole,
      onSelect: () => {
        if (!isCurrent) {
          void handleSwitchWorkspace(item.id)
        }
      }
    }
  })
  return items.length > 0 ? [items] : []
})

async function handleSwitchWorkspace(workspaceId: string) {
  if (switchingWorkspace.value) return
  switchingWorkspace.value = true
  try {
    const targetWs = ws.meta.value.workspaces.find(w => w.id === workspaceId)
    let sub: WorkspaceSettingsSubPage | undefined
    if (route.path.endsWith('/members') && targetWs?.myRole !== 'Guest') sub = 'members'
    else if (route.path.endsWith('/permissions') && hasWorkspacePermission(targetWs, ATLAS_PERMISSIONS.workspaceSchemesView)) sub = 'permissions'
    else if (route.path.endsWith('/workflows')) sub = 'workflows'
    else if (route.path.endsWith('/labels')) sub = 'labels'
    await ws.switchWorkspace(workspaceId, {
      targetPath: getWorkspaceSettingsPath(workspaceId, sub)
    })
  } catch (err) {
    toast.add({
      title: '切换工作区失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    switchingWorkspace.value = false
  }
}

const navGroups = computed<ScopedNavGroup[]>(() => {
  const wsId = activeWorkspace.value?.id
  const items: ScopedNavGroup['items'] = [
    { label: '常规', to: getWorkspaceSettingsNavPath(wsId), icon: 'i-lucide-sliders-horizontal', exact: true }
  ]
  if (!isGuestWorkspace.value) {
    items.push({
      label: '成员与角色',
      to: getWorkspaceSettingsNavPath(wsId, 'members'),
      icon: 'i-lucide-users',
      badge: activeWorkspace.value?.memberCount
    })
  }
  if (
    !isGuestWorkspace.value
    && hasWorkspacePermission(activeWorkspace.value, ATLAS_PERMISSIONS.workspaceSchemesView)
  ) {
    items.push({
      label: '权限方案',
      to: getWorkspaceSettingsNavPath(wsId, 'permissions'),
      icon: 'i-lucide-shield-check'
    })
  }
  items.push(
    {
      label: '工作流模板',
      to: getWorkspaceSettingsNavPath(wsId, 'workflows'),
      icon: 'i-lucide-git-branch'
    },
    {
      label: '标签集模板',
      to: getWorkspaceSettingsNavPath(wsId, 'labels'),
      icon: 'i-lucide-tags'
    }
  )
  return [{ label: '工作区设置', items }]
})
</script>

<template>
  <ScopedSettingsLayout
    storage-key="noa-atlas-workspace-settings-v1"
    :title="title"
    :subtitle="subtitle ?? activeWorkspace?.name"
    :nav-groups="navGroups"
    :content-max-width="contentMaxWidth"
  >
    <template #sidebar-identity="{ collapsed }">
      <UDropdownMenu
        v-if="ws.meta.value.workspaces.length > 1"
        :items="workspaceMenuItems"
        size="md"
        :content="{ side: 'bottom', align: 'start', sideOffset: 6, collisionPadding: 12 }"
        :ui="{ content: 'w-60 min-w-(--reka-dropdown-menu-trigger-width)', item: 'py-2' }"
      >
        <UButton
          v-if="collapsed"
          color="neutral"
          variant="ghost"
          square
          class="mx-auto flex size-10 items-center justify-center rounded-lg p-0"
          :aria-label="`切换工作区：${workspaceName}`"
        >
          <span class="flex size-7 items-center justify-center rounded-md bg-primary text-xs font-semibold text-inverted">
            {{ workspaceInitial }}
          </span>
        </UButton>
        <UButton
          v-else
          color="neutral"
          variant="soft"
          block
          class="min-h-11 justify-start gap-2 rounded-lg px-2 text-left"
          :loading="switchingWorkspace"
          :aria-label="`切换工作区：${workspaceName}`"
        >
          <span class="flex size-7 shrink-0 items-center justify-center rounded-md bg-primary text-xs font-semibold text-inverted">
            {{ workspaceInitial }}
          </span>
          <span class="min-w-0 flex-1">
            <span class="block truncate text-sm font-semibold text-default leading-tight">{{ workspaceName }}</span>
            <span v-if="activeWorkspace" class="block truncate text-xs text-muted leading-tight">
              {{ WORKSPACE_ROLE_META[activeWorkspace.myRole].label }}
            </span>
          </span>
          <UIcon name="i-lucide-chevrons-up-down" class="size-4 shrink-0 text-muted" />
        </UButton>

        <template #workspace-trailing="{ item }">
          <UBadge
            v-if="item.workspaceRole"
            :color="WORKSPACE_ROLE_META[item.workspaceRole].color"
            variant="subtle"
            size="xs"
            class="shrink-0"
          >
            {{ WORKSPACE_ROLE_META[item.workspaceRole].label }}
          </UBadge>
        </template>
      </UDropdownMenu>

      <div v-else class="flex items-center gap-2 rounded-lg px-2 py-1.5" :class="collapsed ? 'justify-center px-0' : ''">
        <span class="flex size-7 shrink-0 items-center justify-center rounded-md bg-primary text-xs font-semibold text-inverted">
          {{ workspaceInitial }}
        </span>
        <div v-if="!collapsed" class="min-w-0">
          <div class="truncate text-sm font-semibold text-default leading-tight">{{ workspaceName }}</div>
          <div v-if="activeWorkspace" class="truncate text-xs text-muted leading-tight">
            {{ WORKSPACE_ROLE_META[activeWorkspace.myRole].label }}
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
