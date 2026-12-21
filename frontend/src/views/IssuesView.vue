<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import type { NavigationMenuItem } from '@nuxt/ui'
import { defineShortcuts, useToast } from '@nuxt/ui/composables'
import { apiClient } from '../api/client'
import {
  ISSUE_PRIORITIES,
  ISSUE_STATUSES,
  PRIORITY_MAP,
  STATUS_MAP,
  type IssueItem,
  type IssuePriority,
  type IssueStatus,
  type ProjectItem
} from '../types/issues'

const route = useRoute()
const router = useRouter()
const toast = useToast()

const projects = ref<ProjectItem[]>([])
const issues = ref<IssueItem[]>([])
const loading = ref(false)
const viewMode = ref<'board' | 'list'>('board')
const searchQuery = ref('')
const statusFilter = ref<'ALL' | IssueStatus>('ALL')
const priorityFilter = ref<'ALL' | IssuePriority>('ALL')

// 看板列配置（默认隐藏 Canceled，列表或筛选时可见）
const boardStatuses = computed(() =>
  ISSUE_STATUSES.filter(s => s.value !== 'Canceled' || statusFilter.value === 'Canceled')
)

const activeProjectKey = computed<string | undefined>(() => {
  const param = route.params.key
  return typeof param === 'string' && param.length > 0 ? param.toUpperCase() : undefined
})

const activeProject = computed(() =>
  projects.value.find(p => p.key === activeProjectKey.value)
)

const pageTitle = computed(() =>
  activeProject.value ? `${activeProject.value.key} · ${activeProject.value.name}` : '全部任务'
)

const filteredIssues = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return issues.value.filter((item) => {
    if (statusFilter.value !== 'ALL' && item.status !== statusFilter.value) {
      return false
    }
    if (priorityFilter.value !== 'ALL' && item.priority !== priorityFilter.value) {
      return false
    }
    if (q) {
      const hay = `${item.identifier} ${item.title} ${item.description ?? ''}`.toLowerCase()
      if (!hay.includes(q)) {
        return false
      }
    }
    return true
  })
})

function issuesByStatus(status: IssueStatus): IssueItem[] {
  return filteredIssues.value.filter(i => i.status === status)
}

const navItems = computed<NavigationMenuItem[][]>(() => [
  [
    {
      label: '全部任务',
      icon: 'i-lucide-layers',
      to: '/',
      active: !activeProjectKey.value,
      badge: String(projects.value.reduce((sum, p) => sum + p.issueCount, 0))
    }
  ],
  projects.value.map(project => ({
    label: `${project.key} · ${project.name}`,
    icon: 'i-lucide-folder-kanban',
    to: `/projects/${project.key}`,
    active: activeProjectKey.value === project.key,
    badge: String(project.issueCount)
  }))
])

const statusFilterItems = [
  { label: '全部状态', value: 'ALL' },
  ...ISSUE_STATUSES.map(s => ({ label: s.label, value: s.value, icon: s.icon }))
]

const priorityFilterItems = [
  { label: '全部优先级', value: 'ALL' },
  ...ISSUE_PRIORITIES.map(p => ({ label: p.label, value: p.value, icon: p.icon }))
]

const statusSelectItems = ISSUE_STATUSES.map(s => ({
  label: s.label,
  value: s.value,
  icon: s.icon
}))

const prioritySelectItems = ISSUE_PRIORITIES.map(p => ({
  label: p.label,
  value: p.value,
  icon: p.icon
}))

const projectSelectItems = computed(() =>
  projects.value.map(p => ({
    label: `${p.key} · ${p.name}`,
    value: p.key
  }))
)

async function loadData() {
  loading.value = true
  try {
    const [projectList, issueList] = await Promise.all([
      apiClient.listProjects(),
      apiClient.listIssues({ projectKey: activeProjectKey.value })
    ])
    projects.value = projectList
    issues.value = issueList
  } catch (err) {
    toast.add({
      title: '加载失败',
      description: err instanceof Error ? err.message : '无法连接后端服务',
      color: 'error',
      icon: 'i-lucide-alert-circle'
    })
  } finally {
    loading.value = false
  }
}

watch(activeProjectKey, () => {
  void loadData()
})

onMounted(() => {
  void loadData()
})

// --- 新建任务弹窗 ---
const createIssueOpen = ref(false)
const createIssueSubmitting = ref(false)
const createIssueForm = reactive<{
  projectKey: string
  title: string
  description: string
  status: IssueStatus
  priority: IssuePriority
}>({
  projectKey: 'ENG',
  title: '',
  description: '',
  status: 'Todo',
  priority: 'Medium'
})

function openCreateIssue(defaultStatus: IssueStatus = 'Todo') {
  createIssueForm.projectKey = activeProjectKey.value ?? projects.value[0]?.key ?? 'ENG'
  createIssueForm.title = ''
  createIssueForm.description = ''
  createIssueForm.status = defaultStatus
  createIssueForm.priority = 'Medium'
  createIssueOpen.value = true
}

async function submitCreateIssue() {
  if (!createIssueForm.title.trim()) {
    toast.add({ title: '请输入任务标题', color: 'warning' })
    return
  }

  createIssueSubmitting.value = true
  try {
    const created = await apiClient.createIssue({
      projectKey: createIssueForm.projectKey,
      title: createIssueForm.title.trim(),
      description: createIssueForm.description.trim() || undefined,
      status: createIssueForm.status,
      priority: createIssueForm.priority
    })
    createIssueOpen.value = false
    toast.add({
      title: `已创建 ${created.identifier}`,
      description: created.title,
      color: 'success',
      icon: 'i-lucide-check-circle-2'
    })
    await loadData()
  } catch (err) {
    toast.add({
      title: '创建任务失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    createIssueSubmitting.value = false
  }
}

// --- 新建项目弹窗 ---
const createProjectOpen = ref(false)
const createProjectSubmitting = ref(false)
const createProjectForm = reactive({
  key: '',
  name: '',
  description: ''
})

function openCreateProject() {
  createProjectForm.key = ''
  createProjectForm.name = ''
  createProjectForm.description = ''
  createProjectOpen.value = true
}

async function submitCreateProject() {
  if (!createProjectForm.key.trim() || !createProjectForm.name.trim()) {
    toast.add({ title: '项目标识和名称不能为空', color: 'warning' })
    return
  }

  createProjectSubmitting.value = true
  try {
    const created = await apiClient.createProject({
      key: createProjectForm.key.trim().toUpperCase(),
      name: createProjectForm.name.trim(),
      description: createProjectForm.description.trim() || undefined
    })
    createProjectOpen.value = false
    toast.add({
      title: `已创建项目 ${created.key}`,
      description: created.name,
      color: 'success',
      icon: 'i-lucide-folder-plus'
    })
    await loadData()
    await router.push(`/projects/${created.key}`)
  } catch (err) {
    toast.add({
      title: '创建项目失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    createProjectSubmitting.value = false
  }
}

// --- 任务详情抽屉 ---
const detailOpen = ref(false)
const detailSaving = ref(false)
const selectedIssue = ref<IssueItem | null>(null)
const editForm = reactive<{
  title: string
  description: string
  status: IssueStatus
  priority: IssuePriority
}>({
  title: '',
  description: '',
  status: 'Todo',
  priority: 'Medium'
})

function openIssueDetail(issue: IssueItem) {
  selectedIssue.value = issue
  editForm.title = issue.title
  editForm.description = issue.description ?? ''
  editForm.status = issue.status
  editForm.priority = issue.priority
  detailOpen.value = true
}

async function saveIssueDetail() {
  if (!selectedIssue.value) return
  if (!editForm.title.trim()) {
    toast.add({ title: '标题不能为空', color: 'warning' })
    return
  }

  detailSaving.value = true
  try {
    await apiClient.updateIssue(selectedIssue.value.id, {
      title: editForm.title.trim(),
      description: editForm.description.trim(),
      status: editForm.status,
      priority: editForm.priority
    })
    toast.add({
      title: `已保存 ${selectedIssue.value.identifier}`,
      color: 'success',
      icon: 'i-lucide-check'
    })
    detailOpen.value = false
    await loadData()
  } catch (err) {
    toast.add({
      title: '保存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    detailSaving.value = false
  }
}

async function deleteSelectedIssue() {
  if (!selectedIssue.value) return
  const target = selectedIssue.value

  detailSaving.value = true
  try {
    await apiClient.deleteIssue(target.id)
    toast.add({
      title: `已删除 ${target.identifier}`,
      color: 'neutral',
      icon: 'i-lucide-trash-2'
    })
    detailOpen.value = false
    selectedIssue.value = null
    await loadData()
  } catch (err) {
    toast.add({
      title: '删除失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    detailSaving.value = false
  }
}

// --- 快捷更新与看板拖拽 ---
const draggingIssueId = ref<string | null>(null)
const dragOverStatus = ref<IssueStatus | null>(null)

function onDragStart(issue: IssueItem, event: DragEvent) {
  draggingIssueId.value = issue.id
  event.dataTransfer?.setData('text/plain', issue.id)
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = 'move'
  }
}

function onDragEnd() {
  draggingIssueId.value = null
  dragOverStatus.value = null
}

async function onDropStatus(targetStatus: IssueStatus) {
  const id = draggingIssueId.value
  dragOverStatus.value = null
  draggingIssueId.value = null
  if (!id) return

  const issue = issues.value.find(i => i.id === id)
  if (!issue || issue.status === targetStatus) return

  await quickUpdateIssue(issue, { status: targetStatus })
}

async function quickUpdateIssue(
  issue: IssueItem,
  patch: { status?: IssueStatus; priority?: IssuePriority }
) {
  const prevStatus = issue.status
  const prevPriority = issue.priority

  if (patch.status) issue.status = patch.status
  if (patch.priority) issue.priority = patch.priority

  try {
    await apiClient.updateIssue(issue.id, patch)
  } catch (err) {
    issue.status = prevStatus
    issue.priority = prevPriority
    toast.add({
      title: '更新失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

// 类似 Linear 的 c 键快速创建任务
defineShortcuts({
  c: () => {
    if (!createIssueOpen.value && !createProjectOpen.value && !detailOpen.value) {
      openCreateIssue()
    }
  }
})
</script>

<template>
  <UDashboardGroup storage="localStorage" storage-key="noa-atlas">
    <UDashboardSidebar collapsible resizable>
      <template #header="{ collapsed }">
        <div class="flex items-center justify-between w-full gap-2 px-1">
          <div class="flex items-center gap-2 min-w-0">
            <UIcon name="i-lucide-square-kanban" class="size-5 text-primary shrink-0" />
            <span v-if="!collapsed" class="font-semibold text-sm text-highlighted truncate">
              Noa Atlas
            </span>
          </div>
          <UColorModeButton v-if="!collapsed" size="xs" />
        </div>
      </template>

      <template #default="{ collapsed }">
        <div class="flex flex-col gap-3">
          <UNavigationMenu
            :collapsed="collapsed"
            :items="navItems"
            orientation="vertical"
          />

          <UButton
            :icon="collapsed ? 'i-lucide-folder-plus' : 'i-lucide-plus'"
            :label="collapsed ? undefined : '新建项目'"
            color="neutral"
            variant="soft"
            size="sm"
            block
            @click="openCreateProject"
          />
        </div>
      </template>

      <template #footer="{ collapsed }">
        <div v-if="!collapsed" class="text-xs text-muted px-2 py-1 flex items-center justify-between w-full">
          <span>Noa.Atlas on Orchard Core + PG18</span>
          <UBadge color="success" variant="subtle" size="xs">EF Core</UBadge>
        </div>
      </template>
    </UDashboardSidebar>

    <UDashboardPanel>
      <template #header>
        <UDashboardNavbar :title="pageTitle">
          <template #leading>
            <UDashboardSidebarCollapse />
          </template>

          <template #right>
            <UTooltip text="新建任务 (快捷键 C)">
              <UButton
                icon="i-lucide-plus"
                label="新建任务"
                size="sm"
                @click="openCreateIssue()"
              />
            </UTooltip>
          </template>
        </UDashboardNavbar>

        <UDashboardToolbar>
          <template #left>
            <UInput
              v-model="searchQuery"
              icon="i-lucide-search"
              placeholder="搜索编号、标题或描述..."
              size="sm"
              class="w-60"
            />

            <USelect
              v-model="statusFilter"
              :items="statusFilterItems"
              value-key="value"
              size="sm"
              class="w-36"
            />

            <USelect
              v-model="priorityFilter"
              :items="priorityFilterItems"
              value-key="value"
              size="sm"
              class="w-36"
            />
          </template>

          <template #right>
            <UFieldGroup size="sm">
              <UButton
                icon="i-lucide-columns-3"
                label="看板"
                :color="viewMode === 'board' ? 'primary' : 'neutral'"
                :variant="viewMode === 'board' ? 'solid' : 'outline'"
                @click="viewMode = 'board'"
              />
              <UButton
                icon="i-lucide-list"
                label="列表"
                :color="viewMode === 'list' ? 'primary' : 'neutral'"
                :variant="viewMode === 'list' ? 'solid' : 'outline'"
                @click="viewMode = 'list'"
              />
            </UFieldGroup>

            <UButton
              icon="i-lucide-refresh-cw"
              color="neutral"
              variant="ghost"
              size="sm"
              :loading="loading"
              @click="loadData"
            />
          </template>
        </UDashboardToolbar>
      </template>

      <template #body>
        <!-- 看板视图 -->
        <div
          v-if="viewMode === 'board'"
          class="flex gap-4 overflow-x-auto pb-4 min-h-full items-start"
        >
          <section
            v-for="col in boardStatuses"
            :key="col.value"
            class="w-72 shrink-0 rounded-lg border bg-elevated/40 p-2.5 transition-colors"
            :class="dragOverStatus === col.value ? 'border-primary bg-primary/5' : 'border-default'"
            @dragover.prevent="dragOverStatus = col.value"
            @dragleave="dragOverStatus = null"
            @drop.prevent="onDropStatus(col.value)"
          >
            <header class="flex items-center justify-between mb-2.5 px-1">
              <div class="flex items-center gap-2">
                <UIcon :name="col.icon" class="size-4 text-muted" />
                <span class="text-sm font-medium text-highlighted">{{ col.label }}</span>
                <UBadge color="neutral" variant="subtle" size="xs">
                  {{ issuesByStatus(col.value).length }}
                </UBadge>
              </div>
              <UButton
                icon="i-lucide-plus"
                color="neutral"
                variant="ghost"
                size="xs"
                @click="openCreateIssue(col.value)"
              />
            </header>

            <div class="flex flex-col gap-2 min-h-24">
              <article
                v-for="issue in issuesByStatus(col.value)"
                :key="issue.id"
                draggable="true"
                class="rounded-md border border-default bg-default p-3 cursor-pointer hover:border-accented transition-colors shadow-xs"
                :class="draggingIssueId === issue.id ? 'opacity-50' : ''"
                @dragstart="onDragStart(issue, $event)"
                @dragend="onDragEnd"
                @click="openIssueDetail(issue)"
              >
                <div class="flex items-center justify-between gap-2 mb-1.5">
                  <span class="text-xs font-mono text-muted">{{ issue.identifier }}</span>
                  <UBadge
                    :color="PRIORITY_MAP[issue.priority].color"
                    :icon="PRIORITY_MAP[issue.priority].icon"
                    variant="subtle"
                    size="xs"
                  >
                    {{ PRIORITY_MAP[issue.priority].label }}
                  </UBadge>
                </div>

                <p class="text-sm font-medium text-highlighted leading-snug line-clamp-2">
                  {{ issue.title }}
                </p>

                <p v-if="issue.description" class="text-xs text-muted mt-1.5 line-clamp-2">
                  {{ issue.description }}
                </p>
              </article>

              <div
                v-if="issuesByStatus(col.value).length === 0"
                class="rounded-md border border-dashed border-muted py-6 text-center text-xs text-dimmed"
              >
                拖拽任务到此列
              </div>
            </div>
          </section>
        </div>

        <!-- 列表视图 -->
        <div v-else class="flex flex-col gap-6 max-w-5xl">
          <section
            v-for="group in ISSUE_STATUSES"
            :key="group.value"
            v-show="issuesByStatus(group.value).length > 0"
            class="flex flex-col gap-1.5"
          >
            <header class="flex items-center gap-2 px-2 py-1 border-b border-default">
              <UIcon :name="group.icon" class="size-4 text-muted" />
              <span class="text-sm font-medium text-highlighted">{{ group.label }}</span>
              <UBadge color="neutral" variant="subtle" size="xs">
                {{ issuesByStatus(group.value).length }}
              </UBadge>
            </header>

            <div
              v-for="issue in issuesByStatus(group.value)"
              :key="issue.id"
              class="flex items-center justify-between gap-3 px-3 py-2 rounded-md border border-transparent hover:border-default hover:bg-elevated/50 transition-colors"
            >
              <div
                class="flex items-center gap-3 min-w-0 flex-1 cursor-pointer"
                @click="openIssueDetail(issue)"
              >
                <span class="text-xs font-mono text-muted w-16 shrink-0">{{ issue.identifier }}</span>
                <span class="text-sm text-highlighted truncate">{{ issue.title }}</span>
              </div>

              <div class="flex items-center gap-2 shrink-0">
                <USelect
                  :model-value="issue.priority"
                  :items="prioritySelectItems"
                  value-key="value"
                  size="xs"
                  class="w-24"
                  @update:model-value="(val: unknown) => quickUpdateIssue(issue, { priority: val as IssuePriority })"
                />
                <USelect
                  :model-value="issue.status"
                  :items="statusSelectItems"
                  value-key="value"
                  size="xs"
                  class="w-28"
                  @update:model-value="(val: unknown) => quickUpdateIssue(issue, { status: val as IssueStatus })"
                />
              </div>
            </div>
          </section>

          <UEmpty
            v-if="filteredIssues.length === 0 && !loading"
            icon="i-lucide-inbox"
            title="暂无匹配的任务"
            description="点击右上角「新建任务」或按快捷键 C 创建第一条任务。"
          />
        </div>
      </template>
    </UDashboardPanel>
  </UDashboardGroup>

  <!-- 新建任务弹窗 -->
  <UModal v-model:open="createIssueOpen" title="新建任务" description="创建后会写入 PostgreSQL issues.issues 表">
    <template #body>
      <div class="flex flex-col gap-4">
        <UFormField label="所属项目" required>
          <USelect
            v-model="createIssueForm.projectKey"
            :items="projectSelectItems"
            value-key="value"
            class="w-full"
          />
        </UFormField>

        <UFormField label="标题" required>
          <UInput
            v-model="createIssueForm.title"
            placeholder="例如：实现任务评论与活动流"
            autofocus
            class="w-full"
            @keydown.meta.enter="submitCreateIssue"
            @keydown.ctrl.enter="submitCreateIssue"
          />
        </UFormField>

        <UFormField label="描述">
          <UTextarea
            v-model="createIssueForm.description"
            placeholder="补充背景、验收标准或技术细节..."
            :rows="4"
            class="w-full"
          />
        </UFormField>

        <div class="grid grid-cols-2 gap-3">
          <UFormField label="状态">
            <USelect
              v-model="createIssueForm.status"
              :items="statusSelectItems"
              value-key="value"
              class="w-full"
            />
          </UFormField>

          <UFormField label="优先级">
            <USelect
              v-model="createIssueForm.priority"
              :items="prioritySelectItems"
              value-key="value"
              class="w-full"
            />
          </UFormField>
        </div>
      </div>
    </template>

    <template #footer>
      <div class="flex justify-end gap-2 w-full">
        <UButton color="neutral" variant="ghost" label="取消" @click="createIssueOpen = false" />
        <UButton label="创建任务" :loading="createIssueSubmitting" @click="submitCreateIssue" />
      </div>
    </template>
  </UModal>

  <!-- 新建项目弹窗 -->
  <UModal v-model:open="createProjectOpen" title="新建项目" description="项目 Key 用于自动生成任务编号（如 OPS-1）">
    <template #body>
      <div class="flex flex-col gap-4">
        <UFormField label="项目 Key" required>
          <UInput
            v-model="createProjectForm.key"
            placeholder="例如：OPS / FE / INFRA"
            class="w-full uppercase"
          />
        </UFormField>

        <UFormField label="项目名称" required>
          <UInput
            v-model="createProjectForm.name"
            placeholder="例如：运维与基础设施"
            class="w-full"
          />
        </UFormField>

        <UFormField label="描述">
          <UTextarea
            v-model="createProjectForm.description"
            placeholder="项目简介..."
            :rows="3"
            class="w-full"
          />
        </UFormField>
      </div>
    </template>

    <template #footer>
      <div class="flex justify-end gap-2 w-full">
        <UButton color="neutral" variant="ghost" label="取消" @click="createProjectOpen = false" />
        <UButton label="创建项目" :loading="createProjectSubmitting" @click="submitCreateProject" />
      </div>
    </template>
  </UModal>

  <!-- 任务详情抽屉 -->
  <USlideover
    v-model:open="detailOpen"
    :title="selectedIssue ? `${selectedIssue.identifier}` : '任务详情'"
    :description="selectedIssue ? `所属项目：${selectedIssue.projectKey}` : ''"
  >
    <template #body>
      <div v-if="selectedIssue" class="flex flex-col gap-4">
        <UFormField label="标题" required>
          <UInput v-model="editForm.title" class="w-full" />
        </UFormField>

        <div class="grid grid-cols-2 gap-3">
          <UFormField label="状态">
            <USelect
              v-model="editForm.status"
              :items="statusSelectItems"
              value-key="value"
              class="w-full"
            />
          </UFormField>

          <UFormField label="优先级">
            <USelect
              v-model="editForm.priority"
              :items="prioritySelectItems"
              value-key="value"
              class="w-full"
            />
          </UFormField>
        </div>

        <UFormField label="描述">
          <UTextarea
            v-model="editForm.description"
            :rows="8"
            placeholder="填写任务详细说明..."
            class="w-full"
          />
        </UFormField>

        <div class="text-xs text-muted border-t border-default pt-3 space-y-1">
          <div>状态：{{ STATUS_MAP[editForm.status].label }}</div>
          <div>创建时间：{{ new Date(selectedIssue.createdAt).toLocaleString('zh-CN') }}</div>
          <div>更新时间：{{ new Date(selectedIssue.updatedAt).toLocaleString('zh-CN') }}</div>
        </div>
      </div>
    </template>

    <template #footer>
      <div class="flex items-center justify-between w-full">
        <UButton
          color="error"
          variant="soft"
          icon="i-lucide-trash-2"
          label="删除"
          :loading="detailSaving"
          @click="deleteSelectedIssue"
        />
        <div class="flex gap-2">
          <UButton color="neutral" variant="ghost" label="取消" @click="detailOpen = false" />
          <UButton label="保存修改" :loading="detailSaving" @click="saveIssueDetail" />
        </div>
      </div>
    </template>
  </USlideover>
</template>
