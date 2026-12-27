<script setup lang="ts">
import {
  PROJECT_WORKFLOW_INHERIT_VALUE,
  type ProjectWorkflowMigrationPreview,
  type WorkflowItem
} from '~/types/atlas'
import {
  getProjectWorkflowSettingsPath,
  resolveProjectByParam,
  SETTINGS_WORKSPACE_WORKFLOWS_PATH
} from '~/utils/settingsNav'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const routeParam = computed(() => String(route.params.id ?? ''))
const project = computed(() => resolveProjectByParam(ws.meta.value.projects, routeParam.value))

useHead({
  title: () => (project.value ? `工作流 · ${project.value.name} · Noa.Atlas` : '工作流 · Noa.Atlas')
})

const workflows = ref<WorkflowItem[]>([])
const loading = ref(false)
const selectedWorkflowId = ref<string>(PROJECT_WORKFLOW_INHERIT_VALUE)
const previewing = ref(false)
const applying = ref(false)
const migrationModalOpen = ref(false)
const migrationPreview = ref<ProjectWorkflowMigrationPreview | null>(null)
const pendingTargetId = ref<string | null>(null)

async function loadWorkflows() {
  loading.value = true
  try {
    workflows.value = await api.listWorkflows()
  } catch (err) {
    toast.add({
      title: '加载工作流模板失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    loading.value = false
  }
}

watch(
  [project, routeParam],
  ([current, raw]) => {
    if (!current) return
    if (raw && raw.toLowerCase() !== current.id.toLowerCase()) {
      void router.replace(getProjectWorkflowSettingsPath(current.id))
      return
    }
    selectedWorkflowId.value = current.workflowId ?? PROJECT_WORKFLOW_INHERIT_VALUE
    if (workflows.value.length === 0) {
      void loadWorkflows()
    }
  },
  { immediate: true }
)

const workflowSelectItems = computed(() => [
  {
    label: project.value?.parentId ? '继承父项目工作流' : '继承工作区默认工作流',
    value: PROJECT_WORKFLOW_INHERIT_VALUE
  },
  ...workflows.value.map(w => ({
    label: `${w.name}${w.strictTransitions ? '（严格流转）' : ''}${w.isWorkspaceDefault ? ' · 工作区默认' : ''}`,
    value: w.id
  }))
])

const isChanged = computed(() => {
  if (!project.value) return false
  return selectedWorkflowId.value !== (project.value.workflowId ?? PROJECT_WORKFLOW_INHERIT_VALUE)
})

const previewedWorkflow = computed<WorkflowItem | null>(() => {
  if (selectedWorkflowId.value !== PROJECT_WORKFLOW_INHERIT_VALUE) {
    return workflows.value.find(w => w.id === selectedWorkflowId.value) ?? null
  }
  const effectiveId = project.value?.effectiveWorkflowId ?? project.value?.effectiveWorkflow.id
  return workflows.value.find(w => w.id === effectiveId)
    ?? workflows.value.find(w => w.isWorkspaceDefault)
    ?? workflows.value[0]
    ?? null
})

const previewStates = computed(() =>
  (previewedWorkflow.value?.states ?? [])
    .slice()
    .sort((a, b) => a.sortOrder - b.sortOrder)
    .map(s => ({
      key: s.id,
      name: s.name,
      category: s.category,
      color: s.color,
      isDefault: s.isDefault
    }))
)

const previewTransitions = computed(() =>
  (previewedWorkflow.value?.transitions ?? []).map(t => ({
    fromKey: t.fromStateId,
    toKey: t.toStateId
  }))
)

async function handleRequestApply() {
  const current = project.value
  if (!current || !isChanged.value || previewing.value) return

  const targetId = selectedWorkflowId.value === PROJECT_WORKFLOW_INHERIT_VALUE
    ? null
    : selectedWorkflowId.value

  previewing.value = true
  try {
    const preview = await api.previewProjectWorkflowMigration(current.id, targetId)
    pendingTargetId.value = targetId
    if (preview.totalAffectedTasks > 0 && preview.items.length > 0) {
      migrationPreview.value = preview
      migrationModalOpen.value = true
      return
    }
    await executeApply(targetId, null)
  } catch (err) {
    toast.add({
      title: '预览工作流迁移失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    previewing.value = false
  }
}

async function executeApply(targetId: string | null, stateMappings: Record<string, string> | null) {
  const current = project.value
  if (!current || applying.value) return
  applying.value = true
  try {
    await api.applyProjectWorkflow(current.id, {
      targetWorkflowId: targetId,
      stateMappings
    })
    migrationModalOpen.value = false
    migrationPreview.value = null
    await ws.refreshMetadata({ force: true })
    await loadWorkflows()
    toast.add({ title: '已切换项目工作流模板', color: 'success' })
  } catch (err) {
    toast.add({
      title: '切换工作流失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    applying.value = false
  }
}
</script>

<template>
  <ProjectSettingsShell :project="project" title="工作流">
    <div v-if="project" class="space-y-4">
      <section class="rounded-lg border border-default bg-default p-4 space-y-4">
        <div class="flex flex-wrap items-start justify-between gap-2">
          <div>
            <h2 class="text-sm font-semibold text-default">套用工作流模板</h2>
            <p class="text-xs text-muted mt-0.5">
              项目仅套用工作区模板库中的工作流，不支持单项目私改状态；切换时若存在活跃任务将引导显式映射。
            </p>
          </div>
          <UButton
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-arrow-up-right"
            label="前往工作区模板库"
            :to="SETTINGS_WORKSPACE_WORKFLOWS_PATH"
          />
        </div>

        <div class="flex flex-col sm:flex-row sm:items-end gap-3">
          <UFormField label="工作流方案" class="flex-1">
            <USelect
              v-model="selectedWorkflowId"
              :items="workflowSelectItems"
              :loading="loading"
              size="sm"
              class="w-full"
            />
          </UFormField>

          <UButton
            size="sm"
            color="primary"
            :loading="previewing || applying"
            :disabled="!isChanged"
            label="切换工作流"
            @click="handleRequestApply"
          />
        </div>
      </section>

      <!-- 只读状态流预览 -->
      <WorkflowFlowPreview
        v-if="previewedWorkflow"
        :states="previewStates"
        :transitions="previewTransitions"
        :strict-transitions="previewedWorkflow.strictTransitions"
      />
    </div>

    <TemplateMigrationModal
      v-model:open="migrationModalOpen"
      mode="workflow"
      :workflow-preview="migrationPreview"
      :submitting="applying"
      @confirm-workflow="(mappings) => executeApply(pendingTargetId, mappings)"
    />
  </ProjectSettingsShell>
</template>
