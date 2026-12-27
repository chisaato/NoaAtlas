<script setup lang="ts">
import {
  PROJECT_LABEL_SET_INHERIT_VALUE,
  type LabelSetItem,
  type ProjectLabelSetMigrationPreview
} from '~/types/atlas'
import {
  getProjectLabelsSettingsPath,
  resolveProjectByParam,
  SETTINGS_WORKSPACE_LABELS_PATH
} from '~/utils/settingsNav'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const routeParam = computed(() => String(route.params.id ?? ''))
const project = computed(() => resolveProjectByParam(ws.meta.value.projects, routeParam.value))

useHead({
  title: () => (project.value ? `标签集 · ${project.value.name} · Noa.Atlas` : '标签集 · Noa.Atlas')
})

const labelSets = ref<LabelSetItem[]>([])
const loading = ref(false)
const selectedLabelSetId = ref<string>(PROJECT_LABEL_SET_INHERIT_VALUE)
const previewing = ref(false)
const applying = ref(false)
const migrationModalOpen = ref(false)
const migrationPreview = ref<ProjectLabelSetMigrationPreview | null>(null)
const pendingTargetId = ref<string | null>(null)

async function loadLabelSets() {
  loading.value = true
  try {
    labelSets.value = await api.listLabelSets()
  } catch (err) {
    toast.add({
      title: '加载标签集模板失败',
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
      void router.replace(getProjectLabelsSettingsPath(current.id))
      return
    }
    selectedLabelSetId.value = current.labelSetId ?? PROJECT_LABEL_SET_INHERIT_VALUE
    if (labelSets.value.length === 0) {
      void loadLabelSets()
    }
  },
  { immediate: true }
)

const labelSetSelectItems = computed(() => [
  {
    label: project.value?.parentId ? '继承父项目标签集' : '继承工作区默认标签集',
    value: PROJECT_LABEL_SET_INHERIT_VALUE
  },
  ...labelSets.value.map(s => ({
    label: `${s.name}（${s.labels.length} 个标签）${s.isDefault ? ' · 工作区默认' : ''}`,
    value: s.id
  }))
])

const isChanged = computed(() => {
  if (!project.value) return false
  return selectedLabelSetId.value !== (project.value.labelSetId ?? PROJECT_LABEL_SET_INHERIT_VALUE)
})

const previewedLabelSet = computed<LabelSetItem | null>(() => {
  if (selectedLabelSetId.value !== PROJECT_LABEL_SET_INHERIT_VALUE) {
    return labelSets.value.find(s => s.id === selectedLabelSetId.value) ?? null
  }
  const effectiveId = project.value?.effectiveLabelSetId
  return labelSets.value.find(s => s.id === effectiveId)
    ?? labelSets.value.find(s => s.isDefault)
    ?? labelSets.value[0]
    ?? null
})

async function handleRequestApply() {
  const current = project.value
  if (!current || !isChanged.value || previewing.value) return

  const targetId = selectedLabelSetId.value === PROJECT_LABEL_SET_INHERIT_VALUE
    ? null
    : selectedLabelSetId.value

  previewing.value = true
  try {
    const preview = await api.previewProjectLabelSetMigration(current.id, targetId)
    pendingTargetId.value = targetId
    if (preview.totalAffectedTasks > 0 && preview.items.length > 0) {
      migrationPreview.value = preview
      migrationModalOpen.value = true
      return
    }
    await executeApply(targetId, null)
  } catch (err) {
    toast.add({
      title: '预览标签集迁移失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    previewing.value = false
  }
}

async function executeApply(targetId: string | null, labelMappings: Record<string, string | null> | null) {
  const current = project.value
  if (!current || applying.value) return
  applying.value = true
  try {
    await api.applyProjectLabelSet(current.id, {
      targetLabelSetId: targetId,
      labelMappings
    })
    migrationModalOpen.value = false
    migrationPreview.value = null
    await ws.refreshMetadata({ force: true })
    await loadLabelSets()
    toast.add({ title: '已切换项目标签集模板', color: 'success' })
  } catch (err) {
    toast.add({
      title: '切换标签集失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    applying.value = false
  }
}
</script>

<template>
  <ProjectSettingsShell :project="project" title="标签集">
    <div v-if="project" class="space-y-4">
      <section class="rounded-lg border border-default bg-default p-4 space-y-4">
        <div class="flex flex-wrap items-start justify-between gap-2">
          <div>
            <h2 class="text-sm font-semibold text-default">套用标签集模板</h2>
            <p class="text-xs text-muted mt-0.5">
              项目仅套用工作区模板库中的标签集，不支持单项目私建标签；切换时将按规则引导迁移已有任务标签。
            </p>
          </div>
          <UButton
            size="xs"
            color="neutral"
            variant="outline"
            icon="i-lucide-arrow-up-right"
            label="前往工作区模板库"
            :to="SETTINGS_WORKSPACE_LABELS_PATH"
          />
        </div>

        <div class="flex flex-col sm:flex-row sm:items-end gap-3">
          <UFormField label="标签集方案" class="flex-1">
            <USelect
              v-model="selectedLabelSetId"
              :items="labelSetSelectItems"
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
            label="切换标签集"
            @click="handleRequestApply"
          />
        </div>
      </section>

      <!-- 只读标签集内容预览 -->
      <section class="rounded-lg border border-default bg-elevated/25 p-4 space-y-3">
        <div class="flex items-center justify-between gap-2">
          <h3 class="text-xs font-semibold text-default">
            模板标签预览<template v-if="previewedLabelSet"> · {{ previewedLabelSet.name }}</template>
          </h3>
          <span v-if="previewedLabelSet" class="text-xs text-muted tabular-nums">
            共 {{ previewedLabelSet.labels.length }} 个
          </span>
        </div>

        <div v-if="loading && !previewedLabelSet" class="flex flex-wrap gap-2">
          <USkeleton v-for="n in 5" :key="n" class="h-6 w-20 rounded-lg" />
        </div>
        <div v-else-if="!previewedLabelSet || previewedLabelSet.labels.length === 0" class="text-xs text-muted">
          该标签集暂无标签。
        </div>
        <div v-else class="flex flex-wrap items-center gap-2">
          <TaskLabelBadge
            v-for="item in previewedLabelSet.labels"
            :key="item.id"
            :label="item"
            size="sm"
          />
        </div>
      </section>
    </div>

    <TemplateMigrationModal
      v-model:open="migrationModalOpen"
      mode="labelSet"
      :label-set-preview="migrationPreview"
      :submitting="applying"
      @confirm-label-set="(mappings) => executeApply(pendingTargetId, mappings)"
    />
  </ProjectSettingsShell>
</template>
