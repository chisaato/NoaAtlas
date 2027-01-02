<script setup lang="ts">
import type { ProjectItem } from '~/types/atlas'
import type { ScopedNavGroup, SettingsContentWidth } from '~/utils/settingsNav'
import {
  getProjectAccessSettingsPath,
  getProjectLabelsSettingsPath,
  getProjectSettingsPath,
  getProjectWorkflowSettingsPath
} from '~/utils/settingsNav'
import { getWorkspacePath } from '~/utils/workspaceRoutes'

const props = withDefaults(defineProps<{
  project: ProjectItem | null
  title: string
  contentMaxWidth?: SettingsContentWidth
}>(), {
  contentMaxWidth: '5xl'
})

const router = useRouter()
const ws = useAtlasWorkspace()

const workspaceId = computed(() => ws.activeWorkspace.value?.id ?? ws.activeWorkspaceId.value)
const workspaceName = computed(() => ws.activeWorkspace.value?.name?.trim() || '')

const navGroups = computed<ScopedNavGroup[]>(() => {
  if (!props.project) return []
  const wsId = workspaceId.value
  return [
    {
      label: '项目设置',
      items: [
        {
          label: '常规',
          to: getProjectSettingsPath(props.project.id, wsId),
          icon: 'i-lucide-sliders-horizontal',
          exact: true
        },
        {
          label: '工作流',
          to: getProjectWorkflowSettingsPath(props.project.id, wsId),
          icon: 'i-lucide-git-branch'
        },
        {
          label: '标签集',
          to: getProjectLabelsSettingsPath(props.project.id, wsId),
          icon: 'i-lucide-tags'
        },
        {
          label: '共享与授权',
          to: getProjectAccessSettingsPath(props.project.id, wsId),
          icon: 'i-lucide-users-round'
        }
      ]
    }
  ]
})

const subtitle = computed(() => {
  if (!props.project) return workspaceName.value || undefined
  return workspaceName.value ? `${workspaceName.value} · ${props.project.name}` : props.project.name
})

function openProjectTasks() {
  if (!props.project) return
  ws.selectScope('project', props.project.id, { resetDisplayToList: true })
  const wsId = workspaceId.value
  void router.push(wsId ? getWorkspacePath(wsId) : '/')
}
</script>

<template>
  <ScopedSettingsLayout
    storage-key="noa-atlas-project-settings-v1"
    :title="title"
    :subtitle="subtitle"
    :nav-groups="navGroups"
    :content-max-width="contentMaxWidth"
  >
    <template #sidebar-identity="{ collapsed }">
      <div v-if="project" class="flex items-center gap-2 rounded-lg px-2 py-1.5" :class="collapsed ? 'justify-center px-0' : ''">
        <span class="flex size-7 shrink-0 items-center justify-center rounded-md bg-primary/12 text-primary ring-1 ring-inset ring-primary/20">
          <UIcon :name="project.isImplicit ? 'i-lucide-notebook-pen' : 'i-lucide-box'" class="size-4" />
        </span>
        <div v-if="!collapsed" class="min-w-0 space-y-0.5">
          <div class="truncate text-sm font-semibold text-default leading-tight">{{ project.name }}</div>
          <div class="flex flex-wrap items-center gap-1.5 text-xs text-muted leading-tight">
            <span class="font-mono">{{ project.effectivePrefix || '#数字' }}</span>
            <span v-if="workspaceName" class="truncate">· {{ workspaceName }}</span>
          </div>
        </div>
      </div>

      <div v-else class="flex items-center gap-2 rounded-lg px-2 py-1.5" :class="collapsed ? 'justify-center px-0' : ''">
        <span class="flex size-7 shrink-0 items-center justify-center rounded-md bg-elevated text-muted">
          <UIcon name="i-lucide-box" class="size-4" />
        </span>
        <span v-if="!collapsed" class="truncate text-sm font-medium text-muted">项目设置</span>
      </div>
    </template>

    <template v-if="project" #actions>
      <slot name="actions" />
      <UButton
        size="sm"
        color="neutral"
        variant="ghost"
        icon="i-lucide-arrow-up-right"
        aria-label="查看任务"
        @click="openProjectTasks"
      >
        <span class="hidden sm:inline">查看任务</span>
      </UButton>
    </template>

    <div v-if="!ws.meta.value.loaded" class="space-y-4">
      <USkeleton class="h-56 w-full rounded-lg" />
      <USkeleton class="h-40 w-full rounded-lg" />
    </div>

    <template v-else-if="!project">
      <slot name="empty">
        <div class="rounded-lg border border-default bg-elevated/30 p-8 text-center space-y-3">
          <UIcon name="i-lucide-folder-x" class="mx-auto size-8 text-muted" />
          <h2 class="text-sm font-medium text-default">未找到该项目</h2>
          <p class="text-xs text-muted">项目可能已被移动至其他工作区，或当前账号无访问权限。</p>
          <div class="flex items-center justify-center pt-1">
            <UButton size="sm" color="primary" variant="soft" label="返回工作台" :to="workspaceId ? getWorkspacePath(workspaceId) : '/'" />
          </div>
        </div>
      </slot>
    </template>

    <slot v-else />
  </ScopedSettingsLayout>
</template>
