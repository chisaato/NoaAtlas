<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import {
  WORKSPACE_ROLE_META,
  type CycleItem,
  type PrincipalContext,
  type PrincipalItem,
  type ProjectItem,
  type SavedViewItem,
  type WorkspaceItem,
  type WorkspaceRole
} from '~/types/atlas'
import type { ScopeKind } from '~/composables/useAtlasWorkspace'
import { STORAGE_PATH, getProjectSettingsPath, getWorkspaceSettingsNavPath } from '~/utils/settingsNav'
import { getWorkspacePath, getWorkspaceProjectsPath } from '~/utils/workspaceRoutes'

const props = defineProps<{
  me: PrincipalContext | null
  workspaces: WorkspaceItem[]
  activeWorkspace: WorkspaceItem | null
  principals: PrincipalItem[]
  formalProjects: Array<ProjectItem & { depth: number }>
  implicitProjects: ProjectItem[]
  cycles: CycleItem[]
  savedViews: SavedViewItem[]
  scopeKind: ScopeKind
  scopeId?: string
  activeViewId?: string
  inDetailPage?: boolean
  activeSection?: 'issues' | 'projects' | 'detail'
}>()

const emit = defineEmits<{
  switchWorkspace: [workspaceId: string]
  createWorkspace: []
  selectScope: [kind: ScopeKind, id: string]
  openIssues: []
  toggleView: [view: SavedViewItem]
  deleteView: [view: SavedViewItem]
  openCreateTask: []
  openCreateProject: []
  openCreateCycle: []
  openCreateView: []
  switchPrincipal: [principalId: string]
}>()

const open = defineModel<boolean>('open', { default: false })
const colorMode = useColorMode()
const api = useAtlasApi()
const wsStore = useAtlasWorkspace()
const router = useRouter()
const loggingOut = ref(false)

const resolvedSection = computed<'issues' | 'projects' | 'detail'>(() =>
  props.activeSection ?? (props.inDetailPage ? 'detail' : 'issues')
)

const isGuestWorkspace = computed(() => props.activeWorkspace?.myRole === 'Guest')

const currentWorkspaceId = computed(() => props.activeWorkspace?.id ?? wsStore.activeWorkspaceId.value)

const projectsCatalogPath = computed(() =>
  currentWorkspaceId.value ? getWorkspaceProjectsPath(currentWorkspaceId.value) : '/projects'
)

const starredFormalProjects = computed(() =>
  props.formalProjects.filter(p => Boolean(p.isStarred))
)

const displayedFormalProjects = computed(() => {
  if (starredFormalProjects.value.length > 0) {
    return starredFormalProjects.value
  }
  if (isGuestWorkspace.value && props.formalProjects.length <= 3) {
    return props.formalProjects
  }
  return []
})

function canOpenProjectSettings(proj: ProjectItem): boolean {
  if (!isGuestWorkspace.value) return true
  return Boolean(props.me?.principalId && proj.ownerPrincipalId === props.me.principalId)
}

const crossWorkspaceStarredProjects = computed(() => {
  const currentId = currentWorkspaceId.value?.toLowerCase()
  return wsStore.starredProjects.value.filter(
    item => !currentId || item.workspaceId.toLowerCase() !== currentId
  )
})

// 当前选中的未星标正式项目在侧栏保留临时激活项，避免丢失上下文
const activeUnstarredProject = computed(() => {
  if (props.scopeKind !== 'project' || !props.scopeId) return null
  if (displayedFormalProjects.value.some(p => p.id === props.scopeId)) return null
  return props.formalProjects.find(p => p.id === props.scopeId) ?? null
})

function closeMobileDrawer() {
  open.value = false
}

function handleSelectScope(kind: ScopeKind, id: string) {
  closeMobileDrawer()
  emit('selectScope', kind, id)
}

function handleOpenIssues() {
  closeMobileDrawer()
  emit('openIssues')
}

function handleToggleView(view: SavedViewItem) {
  closeMobileDrawer()
  emit('toggleView', view)
}

function handleOpenCreateTask() {
  closeMobileDrawer()
  emit('openCreateTask')
}

function handleOpenCreateProject() {
  closeMobileDrawer()
  emit('openCreateProject')
}

function handleOpenCreateCycle() {
  closeMobileDrawer()
  emit('openCreateCycle')
}

function handleOpenCreateView() {
  closeMobileDrawer()
  emit('openCreateView')
}

function handleSwitchPrincipal(principalId: string) {
  closeMobileDrawer()
  emit('switchPrincipal', principalId)
}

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

// 提取当前工作区名称与首字母徽章文案
const workspaceName = computed(() => props.activeWorkspace?.name?.trim() || 'Noa.Atlas')

const workspaceInitial = computed(() => getDisplayInitial(props.activeWorkspace?.name, 'NA'))

type WorkspaceSwitchItem = Omit<DropdownMenuItem, 'slot'> & {
  slot: 'workspace'
  workspaceRole: WorkspaceRole
  isDefaultWorkspace?: boolean
}

type WorkspaceActionItem = Omit<DropdownMenuItem, 'slot'> & {
  slot?: never
}

type WorkspaceMenuItem = WorkspaceSwitchItem | WorkspaceActionItem

const toast = useToast()
const settingDefaultWorkspace = ref(false)

const workspaceMenuItems = computed<WorkspaceMenuItem[][]>(() => {
  const workspaceItems: WorkspaceSwitchItem[] = props.workspaces.map((ws) => {
    const isCurrent = ws.id === props.activeWorkspace?.id
    return {
      label: ws.name,
      icon: isCurrent ? 'i-lucide-check' : 'i-lucide-building-2',
      slot: 'workspace',
      workspaceRole: ws.myRole,
      isDefaultWorkspace: ws.isDefault,
      onSelect: () => {
        closeMobileDrawer()
        if (!isCurrent) {
          emit('switchWorkspace', ws.id)
        }
      }
    }
  })

  const actionItems: WorkspaceActionItem[] = []
  if (props.activeWorkspace && !props.activeWorkspace.isDefault) {
    const targetWs = props.activeWorkspace
    actionItems.push({
      label: '设为我的默认工作区',
      icon: 'i-lucide-star',
      disabled: settingDefaultWorkspace.value,
      onSelect: async () => {
        closeMobileDrawer()
        if (isOfflineNow()) {
          useOfflineSync().notifyOnlineRequired('设置默认工作区')
          return
        }
        settingDefaultWorkspace.value = true
        try {
          await api.setDefaultWorkspace(targetWs.id)
          const wsStore = useAtlasWorkspace()
          await wsStore.refreshMetadata({ force: true })
          toast.add({ title: `已将「${targetWs.name}」设为我的默认工作区`, color: 'success' })
        } catch (err) {
          toast.add({
            title: '设置默认工作区失败',
            description: err instanceof Error ? err.message : '未知错误',
            color: 'error'
          })
        } finally {
          settingDefaultWorkspace.value = false
        }
      }
    })
  }
  if (!isGuestWorkspace.value) {
    actionItems.push({
      label: '工作区设置与成员',
      icon: 'i-lucide-settings',
      to: getWorkspaceSettingsNavPath(currentWorkspaceId.value),
      disabled: !props.activeWorkspace,
      onSelect: () => {
        closeMobileDrawer()
      }
    })
  }
  actionItems.push({
    label: '新建工作区',
    icon: 'i-lucide-plus',
    onSelect: () => {
      closeMobileDrawer()
      emit('createWorkspace')
    }
  })

  return workspaceItems.length > 0 ? [workspaceItems, actionItems] : [actionItems]
})

// 提取用户首字符作为左下角头像徽章文案
const avatarInitial = computed(() => {
  const raw = (props.me?.displayName || props.me?.username || '').trim()
  return raw ? Array.from(raw)[0]!.toUpperCase() : 'U'
})

async function handleLogout() {
  if (loggingOut.value) return
  loggingOut.value = true
  closeMobileDrawer()
  try {
    await api.logout()
  } finally {
    loggingOut.value = false
    await router.replace('/login')
  }
}

const accountMenuItems = computed<DropdownMenuItem[][]>(() => {
  const sync = useOfflineSync()
  const attentionCount = sync.totalAttentionCount.value
  const primaryItems: DropdownMenuItem[] = [
    {
      label: '账号与安全',
      icon: 'i-lucide-user-cog',
      to: '/settings/account',
      onSelect: () => {
        closeMobileDrawer()
      }
    },
    {
      label: attentionCount > 0 ? `本地缓存与同步 (${attentionCount})` : '本地缓存与同步',
      icon: 'i-lucide-database',
      to: STORAGE_PATH,
      onSelect: () => {
        closeMobileDrawer()
      }
    },
    {
      label: colorMode.value === 'dark' ? '切换浅色模式' : '切换深色模式',
      icon: colorMode.value === 'dark' ? 'i-lucide-sun' : 'i-lucide-moon',
      onSelect: () => {
        colorMode.preference = colorMode.value === 'dark' ? 'light' : 'dark'
      }
    }
  ]

  if (props.me?.isInstanceAdmin) {
    primaryItems.push({
      label: '超管后台',
      icon: 'i-lucide-shield',
      to: '/admin',
      onSelect: () => {
        closeMobileDrawer()
      }
    })
  }

  return [
    primaryItems,
    [
      {
        label: '退出登录',
        icon: 'i-lucide-log-out',
        color: 'error',
        disabled: loggingOut.value,
        onSelect: () => {
          void handleLogout()
        }
      }
    ]
  ]
})
</script>

<template>
  <UDashboardSidebar
    v-model:open="open"
    collapsible
    resizable
    :default-size="14.5"
    :min-size="12"
    :max-size="21"
    :ui="{ header: 'min-h-12 pt-safe px-3', body: 'px-2.5 py-3 overflow-x-hidden', footer: 'p-2.5 pb-safe' }"
  >
    <template #header="{ collapsed }">
      <div
        class="flex w-full items-center gap-1.5"
        :class="collapsed ? 'justify-center' : 'justify-between'"
      >
        <UDropdownMenu
          :items="workspaceMenuItems"
          size="md"
          :content="{ side: 'bottom', align: 'start', sideOffset: 6, collisionPadding: 12 }"
          :ui="{ content: 'w-64 min-w-(--reka-dropdown-menu-trigger-width)', item: 'py-2' }"
        >
          <UButton
            v-if="collapsed"
            color="neutral"
            variant="ghost"
            square
            class="mx-auto flex size-10 items-center justify-center rounded-lg p-0"
            :aria-label="`切换工作区：${workspaceName}`"
          >
            <span class="flex size-7 items-center justify-center rounded-md bg-primary text-inverted font-semibold text-xs">
              {{ workspaceInitial }}
            </span>
          </UButton>

          <UButton
            v-else
            color="neutral"
            variant="ghost"
            class="min-h-10 min-w-0 flex-1 justify-start gap-2 rounded-lg px-1.5 text-left"
            :aria-label="`切换工作区：${workspaceName}`"
          >
            <span class="flex size-6 shrink-0 items-center justify-center rounded-md bg-primary text-inverted font-semibold text-xs">
              {{ workspaceInitial }}
            </span>
            <span class="truncate text-sm font-semibold text-default">
              {{ workspaceName }}
            </span>
            <UBadge
              v-if="isGuestWorkspace"
              color="neutral"
              variant="subtle"
              size="xs"
              class="shrink-0"
            >
              访客
            </UBadge>
            <UIcon name="i-lucide-chevrons-up-down" class="ml-auto size-4 shrink-0 text-muted" />
          </UButton>

          <template #workspace-trailing="{ item }">
            <div class="flex items-center gap-1 shrink-0">
              <UBadge
                v-if="item.isDefaultWorkspace"
                color="primary"
                variant="soft"
                size="xs"
              >
                默认
              </UBadge>
              <UBadge
                v-if="item.workspaceRole"
                :color="WORKSPACE_ROLE_META[item.workspaceRole].color"
                variant="subtle"
                size="xs"
              >
                {{ WORKSPACE_ROLE_META[item.workspaceRole].label }}
              </UBadge>
            </div>
          </template>
        </UDropdownMenu>

        <div v-if="!collapsed" class="flex items-center shrink-0">
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            icon="i-lucide-square-pen"
            aria-label="新建任务"
            @click="handleOpenCreateTask"
          />
        </div>
      </div>
    </template>

    <template #default="{ collapsed }">
      <div class="space-y-4">
        <!-- 当前范围的任务列表与全部项目目录入口 -->
        <div class="space-y-0.5">
          <UButton
            block
            size="sm"
            :color="resolvedSection === 'issues' ? 'primary' : 'neutral'"
            :variant="resolvedSection === 'issues' ? 'soft' : 'ghost'"
            icon="i-lucide-circle-dot"
            :label="collapsed ? undefined : 'Issues'"
            class="justify-start text-[13px]"
            @click="handleOpenIssues"
          />
          <UButton
            block
            size="sm"
            :to="projectsCatalogPath"
            :color="resolvedSection === 'projects' ? 'primary' : 'neutral'"
            :variant="resolvedSection === 'projects' ? 'soft' : 'ghost'"
            icon="i-lucide-folder-kanban"
            :label="collapsed ? undefined : '项目目录'"
            class="justify-start text-[13px]"
            @click="closeMobileDrawer()"
          />
        </div>

        <!-- 项目树（仅展示已星标正式项目 + 跨工作区星标直达 + 当前未星标兜底 + 速记本） -->
        <div v-if="!collapsed" class="space-y-0.5">
          <div class="flex items-center justify-between px-2 py-0.5">
            <span class="text-xs font-medium text-muted">Projects</span>
            <div class="flex items-center gap-0.5">
              <UButton
                :to="projectsCatalogPath"
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-list"
                aria-label="浏览全部项目"
                title="浏览全部项目"
                @click="closeMobileDrawer()"
              />
              <UButton
                v-if="!isGuestWorkspace"
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-plus"
                aria-label="新建项目"
                @click="handleOpenCreateProject"
              />
            </div>
          </div>

          <div v-for="proj in displayedFormalProjects" :key="proj.id" class="group relative flex items-center min-w-0">
            <UButton
              block
              size="sm"
              :color="scopeKind === 'project' && scopeId === proj.id ? 'primary' : 'neutral'"
              :variant="scopeKind === 'project' && scopeId === proj.id ? 'soft' : 'ghost'"
              class="min-w-0 flex-1 justify-start text-[13px]"
              :class="canOpenProjectSettings(proj) ? 'pr-10 lg:pr-2.5' : 'pr-2.5'"
              @click="handleSelectScope('project', proj.id)"
            >
              <UIcon name="i-lucide-box" class="size-4 shrink-0 text-muted" />
              <span class="truncate" :title="proj.keyPrefix ? `${proj.keyPrefix} · ${proj.name}` : proj.name">{{ proj.name }}</span>
              <span
                class="ml-auto font-mono text-xs text-muted tabular-nums transition-opacity"
                :class="canOpenProjectSettings(proj) ? 'lg:group-hover:opacity-0' : ''"
              >{{ proj.taskCount }}</span>
            </UButton>
            <UButton
              v-if="canOpenProjectSettings(proj)"
              :to="getProjectSettingsPath(proj.id, currentWorkspaceId)"
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-sliders-horizontal"
              class="absolute right-0.5 min-h-9 min-w-9 lg:min-h-0 lg:min-w-0 justify-center opacity-100 lg:opacity-0 lg:group-hover:opacity-100 lg:focus-visible:opacity-100 transition-opacity"
              aria-label="项目设置"
              @click.stop="closeMobileDrawer()"
            />
          </div>

          <div v-if="activeUnstarredProject" class="group relative flex items-center min-w-0">
            <UButton
              block
              size="sm"
              color="primary"
              variant="soft"
              class="min-w-0 flex-1 justify-start text-[13px] pr-10"
              @click="handleSelectScope('project', activeUnstarredProject.id)"
            >
              <UIcon name="i-lucide-box" class="size-4 shrink-0 text-primary" />
              <span class="truncate">{{ activeUnstarredProject.name }}</span>
            </UButton>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-star"
              class="absolute right-0.5 justify-center text-muted hover:text-warning"
              aria-label="星标当前项目"
              title="星标固定到侧栏"
              @click.stop="wsStore.toggleProjectStar(activeUnstarredProject.id)"
            />
          </div>

          <NuxtLink
            v-if="displayedFormalProjects.length === 0"
            :to="projectsCatalogPath"
            class="flex items-center gap-1.5 rounded-lg px-2 py-1.5 text-xs text-muted transition-colors hover:bg-elevated/70 hover:text-default"
            @click="closeMobileDrawer()"
          >
            <UIcon name="i-lucide-star" class="size-3.5 shrink-0" />
            <span class="truncate">去项目目录星标常用项目 →</span>
          </NuxtLink>

          <div v-if="crossWorkspaceStarredProjects.length > 0" class="pt-2.5 space-y-0.5">
            <div class="px-2 py-0.5 text-xs font-medium text-muted">
              跨空间星标
            </div>
            <UButton
              v-for="ext in crossWorkspaceStarredProjects"
              :key="`${ext.workspaceId}:${ext.id}`"
              block
              size="sm"
              color="neutral"
              variant="ghost"
              :to="{ path: getWorkspacePath(ext.workspaceId), query: { scope: 'project', scopeId: ext.id } }"
              class="min-w-0 justify-start text-[13px] pr-2.5"
              @click="closeMobileDrawer()"
            >
              <UIcon name="i-lucide-arrow-up-right" class="size-3.5 shrink-0 text-muted" />
              <span class="min-w-0 flex-1 text-left">
                <span class="block truncate" :title="`${ext.name}（${ext.workspaceName}）`">{{ ext.name }}</span>
                <span class="flex items-center gap-1 text-xs text-muted leading-tight">
                  <span class="truncate">{{ ext.workspaceName }}</span>
                  <span v-if="ext.workspaceRole === 'Guest'" class="shrink-0">· 访客</span>
                </span>
              </span>
              <span class="ml-auto font-mono text-xs text-muted tabular-nums shrink-0">{{ ext.taskCount }}</span>
            </UButton>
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
                class="min-w-0 flex-1 justify-start text-[13px] pr-10 lg:pr-2.5"
                @click="handleSelectScope('project', proj.id)"
              >
                <UIcon name="i-lucide-notebook-pen" class="size-4 shrink-0 text-muted" />
                <span class="truncate">{{ proj.name }}</span>
                <span class="ml-auto font-mono text-xs text-muted tabular-nums lg:group-hover:opacity-0 transition-opacity">{{ proj.taskCount }}</span>
              </UButton>
              <UButton
                v-if="canOpenProjectSettings(proj)"
                :to="getProjectSettingsPath(proj.id, currentWorkspaceId)"
                size="xs"
                color="neutral"
                variant="ghost"
                icon="i-lucide-sliders-horizontal"
                class="absolute right-0.5 min-h-9 min-w-9 lg:min-h-0 lg:min-w-0 justify-center opacity-100 lg:opacity-0 lg:group-hover:opacity-100 lg:focus-visible:opacity-100 transition-opacity"
                aria-label="速记本设置"
                @click.stop="closeMobileDrawer()"
              />
            </div>
          </div>
        </div>

        <!-- Cycles（范围层：由用户主动跨项目挑选任务的周期拼盘） -->
        <div v-if="!collapsed" class="space-y-0.5">
          <div class="flex items-center justify-between px-2 py-0.5">
            <span class="text-xs font-medium text-muted">Cycles</span>
            <UButton
              v-if="!isGuestWorkspace"
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-plus"
              aria-label="新建 Cycle"
              @click="handleOpenCreateCycle"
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
            @click="handleSelectScope('cycle', c.id)"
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
              @click="handleOpenCreateView"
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
              class="min-w-0 flex-1 justify-start text-[13px] pr-10 lg:pr-7"
              @click="handleToggleView(v)"
            />

            <UButton
              v-if="pendingDeleteViewId === v.id"
              size="xs"
              color="error"
              variant="soft"
              label="确认"
              class="absolute right-0.5 shrink-0 min-h-9 lg:min-h-0"
              :aria-label="`确认删除视图 ${v.name}`"
              @click.stop="confirmDelete(v)"
            />
            <UButton
              v-else
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-trash-2"
              class="absolute right-0.5 shrink-0 min-h-9 min-w-9 lg:min-h-0 lg:min-w-0 justify-center opacity-100 lg:opacity-0 lg:group-hover:opacity-100 lg:focus-visible:opacity-100 transition-opacity"
              :aria-label="`删除视图 ${v.name}`"
              @click.stop="pendingDeleteViewId = v.id"
            />
          </div>
        </div>
      </div>
    </template>

    <template #footer="{ collapsed }">
      <div v-if="me" class="w-full space-y-2">
        <USelect
          v-if="!collapsed && principals.length > 0 && me.authMethod === 'dev_mock'"
          :model-value="me.principalId"
          :items="principalSwitchItems"
          size="xs"
          class="w-full"
          aria-label="切换 DevMock 身份视角"
          @update:model-value="handleSwitchPrincipal"
        />

        <UDropdownMenu
          :items="accountMenuItems"
          size="md"
          :content="{ side: 'top', align: 'start', sideOffset: 8, collisionPadding: 12 }"
          :ui="{ content: 'w-56 min-w-(--reka-dropdown-menu-trigger-width)', item: 'py-2' }"
        >
          <UButton
            v-if="collapsed"
            color="neutral"
            variant="ghost"
            square
            class="mx-auto flex size-10 items-center justify-center rounded-lg p-0"
            :aria-label="`${me.displayName || me.username} 账号与设置菜单`"
          >
            <span class="flex size-8 items-center justify-center rounded-full bg-primary/12 text-xs font-semibold text-primary ring-1 ring-inset ring-primary/20">
              {{ avatarInitial }}
            </span>
          </UButton>

          <UButton
            v-else
            color="neutral"
            variant="ghost"
            block
            class="min-h-12 w-full justify-start gap-2.5 rounded-lg px-2 py-1.5 text-left"
            :aria-label="`${me.displayName || me.username} 账号与设置菜单`"
          >
            <span class="flex size-8 shrink-0 items-center justify-center rounded-full bg-primary/12 text-xs font-semibold text-primary ring-1 ring-inset ring-primary/20">
              {{ avatarInitial }}
            </span>
            <span class="min-w-0 flex-1">
              <span class="block truncate text-sm font-medium leading-tight text-default">
                {{ me.displayName || me.username }}
              </span>
              <span class="mt-0.5 flex min-w-0 items-center gap-1 text-xs leading-tight text-muted">
                <span class="truncate">{{ me.username || me.authMethod }}</span>
                <span v-if="me.isInstanceAdmin" class="shrink-0 font-medium text-primary">· 超管</span>
              </span>
            </span>
            <UIcon name="i-lucide-chevrons-up-down" class="size-4 shrink-0 text-muted" />
          </UButton>
        </UDropdownMenu>
      </div>
    </template>
  </UDashboardSidebar>
</template>
