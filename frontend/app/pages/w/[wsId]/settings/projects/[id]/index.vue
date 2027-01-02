<script setup lang="ts">
import { PROJECT_VISIBILITY_META } from '~/types/atlas'
import {
  getProjectAccessSettingsPath,
  getProjectSettingsPath,
  getProjectWorkflowSettingsPath,
  isProjectPrefixOverridden,
  isProjectWorkflowOverridden,
  resolveProjectByParam
} from '~/utils/settingsNav'
import {
  clearSettingsDraft,
  readSettingsDraft,
  writeSettingsDraft
} from '~/utils/pagePersistence'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const cache = useAtlasCache()
const sync = useOfflineSync()
const toast = useToast()

const routeParam = computed(() => String(route.params.id ?? ''))
const project = computed(() => resolveProjectByParam(ws.meta.value.projects, routeParam.value))

useHead({
  title: () => (project.value ? `常规设置 · ${project.value.name} · Noa.Atlas` : '项目设置 · Noa.Atlas')
})

const form = reactive({
  name: '',
  keyPrefix: '',
  description: '',
  agentInstructions: '',
  isImplicit: false
})

const saving = ref(false)

const parentProject = computed(() => {
  const pid = project.value?.parentId
  if (!pid) return null
  return ws.meta.value.projects.find(p => p.id === pid) ?? null
})

function syncFormFromProject(restoreDraft = false) {
  const current = project.value
  if (!current) return
  const ns = cache.resolveNamespace()
  if (restoreDraft && ns) {
    const saved = readSettingsDraft(ns.userId, ns.workspaceId, `project:${current.id}`)
    if (saved) {
      form.name = typeof saved.fields.name === 'string' ? saved.fields.name : current.name
      form.keyPrefix = typeof saved.fields.keyPrefix === 'string' ? saved.fields.keyPrefix : (current.keyPrefix ?? '')
      form.description = typeof saved.fields.description === 'string' ? saved.fields.description : (current.description ?? '')
      form.agentInstructions = typeof saved.fields.agentInstructions === 'string' ? saved.fields.agentInstructions : (current.agentInstructions ?? '')
      form.isImplicit = typeof saved.fields.isImplicit === 'boolean' ? saved.fields.isImplicit : current.isImplicit
      return
    }
  }
  form.name = current.name
  form.keyPrefix = current.keyPrefix ?? ''
  form.description = current.description ?? ''
  form.agentInstructions = current.agentInstructions ?? ''
  form.isImplicit = current.isImplicit
}

watch(
  [project, routeParam],
  ([current, raw]) => {
    if (!current) return
    if (raw && raw.toLowerCase() !== current.id.toLowerCase()) {
      void router.replace(getProjectSettingsPath(current.id, ws.activeWorkspaceId.value))
      return
    }
    syncFormFromProject(true)
  },
  { immediate: true }
)

const isDirty = computed(() => {
  const current = project.value
  if (!current) return false
  return form.name.trim() !== current.name
    || form.keyPrefix.trim().toUpperCase() !== (current.keyPrefix ?? '').toUpperCase()
    || form.description.trim() !== (current.description ?? '')
    || form.agentInstructions.trim() !== (current.agentInstructions ?? '')
    || form.isImplicit !== current.isImplicit
})

watch(
  [() => form.name, () => form.keyPrefix, () => form.description, () => form.agentInstructions, () => form.isImplicit],
  () => {
    const current = project.value
    const ns = cache.resolveNamespace()
    if (!ns || !current) return
    const key = `project:${current.id}`
    if (isDirty.value) {
      writeSettingsDraft(ns.userId, ns.workspaceId, key, {
        name: form.name,
        keyPrefix: form.keyPrefix,
        description: form.description,
        agentInstructions: form.agentInstructions,
        isImplicit: form.isImplicit
      })
    } else {
      clearSettingsDraft(ns.userId, ns.workspaceId, key)
    }
  }
)

const prefixIsOverridden = computed(() =>
  isProjectPrefixOverridden({ keyPrefix: form.keyPrefix })
)

const workflowIsOverridden = computed(() =>
  isProjectWorkflowOverridden(project.value)
)

const effectivePreviewWorkflow = computed(() => project.value?.effectiveWorkflow ?? null)

const visibilityMeta = computed(() =>
  project.value ? PROJECT_VISIBILITY_META[project.value.visibility] : null
)

function resetForm() {
  const current = project.value
  const ns = cache.resolveNamespace()
  if (ns && current) {
    clearSettingsDraft(ns.userId, ns.workspaceId, `project:${current.id}`)
  }
  syncFormFromProject(false)
}

async function handleSave() {
  const current = project.value
  if (!current || !form.name.trim()) return
  if (typeof navigator !== 'undefined' && !navigator.onLine) {
    sync.notifyOnlineRequired('保存项目设置')
    return
  }

  saving.value = true
  try {
    const trimmedPrefix = form.keyPrefix.trim().toUpperCase()
    const trimmedInstructions = form.agentInstructions.trim()
    await api.updateProject(current.id, {
      name: form.name.trim(),
      description: form.description.trim(),
      keyPrefix: trimmedPrefix || undefined,
      clearKeyPrefix: !trimmedPrefix,
      agentInstructions: trimmedInstructions || undefined,
      clearAgentInstructions: !trimmedInstructions,
      isImplicit: form.isImplicit
    })
    const ns = cache.resolveNamespace()
    if (ns) {
      clearSettingsDraft(ns.userId, ns.workspaceId, `project:${current.id}`)
    }
    await ws.refreshMetadata({ force: true })
    toast.add({ title: '项目设置已保存', color: 'success' })
  } catch (err) {
    toast.add({
      title: '保存项目设置失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <ProjectSettingsShell :project="project" title="常规">
    <form v-if="project" class="space-y-6" @submit.prevent="handleSave">
      <!-- 基本信息 -->
      <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div class="flex flex-wrap items-center gap-2">
          <UBadge color="neutral" variant="soft" size="xs" class="font-mono">
            {{ project.effectivePrefix || '#数字' }}
          </UBadge>
          <UBadge v-if="parentProject" color="neutral" variant="subtle" size="xs">
            父级：{{ parentProject.name }}
          </UBadge>
          <UBadge v-if="project.isImplicit" color="info" variant="subtle" size="xs">
            个人速记本
          </UBadge>
          <span class="text-xs text-muted tabular-nums">{{ project.taskCount }} 个任务</span>
        </div>

        <div class="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <UFormField label="项目名称" required>
            <UInput
              v-model="form.name"
              placeholder="例如：核心引擎 / 家庭清单"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </UFormField>

          <UFormField help="留空继承父级或使用 #数字，修改后旧编号自动保留别名">
            <template #label>
              <span class="inline-flex flex-wrap items-center gap-1.5">
                <span>短前缀</span>
                <UBadge
                  :color="prefixIsOverridden ? 'primary' : 'neutral'"
                  variant="subtle"
                  size="xs"
                >
                  {{ prefixIsOverridden ? '项目自定义' : '继承父级 / #数字' }}
                </UBadge>
              </span>
            </template>
            <UInput
              v-model="form.keyPrefix"
              placeholder="如 ATLAS、CORE"
              autocorrect="off"
              autocapitalize="none"
              spellcheck="false"
              :ui="{ base: 'text-base sm:text-sm font-mono uppercase' }"
              class="w-full"
            />
          </UFormField>
        </div>

        <UFormField label="描述">
          <UTextarea
            v-model="form.description"
            :rows="3"
            placeholder="可选说明..."
            :ui="{ base: 'text-base sm:text-sm' }"
            class="w-full"
          />
        </UFormField>

        <UCheckbox
          v-model="form.isImplicit"
          label="标记为个人隐性速记本（不参与正式工程视图，除非显式筛选）"
        />
      </section>

      <!-- Agent 上下文指令 -->
      <section class="space-y-3 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <UFormField help="Markdown 格式，运行 atlas context 时自动注入给 AI；留空则清空本项目自身指令（仍继承父项目指令）">
          <template #label>
            <div class="flex flex-wrap items-center gap-1.5">
              <span>Agent 指令（atlas context）</span>
              <UBadge
                :color="form.agentInstructions.trim() ? 'primary' : 'neutral'"
                variant="subtle"
                size="xs"
              >
                {{ form.agentInstructions.trim() ? '项目自定义' : '未设置' }}
              </UBadge>
              <span class="text-xs font-normal text-muted tabular-nums">
                {{ form.agentInstructions.trim().length }} / 16000
              </span>
            </div>
          </template>
          <UTextarea
            v-model="form.agentInstructions"
            :rows="5"
            :maxlength="16000"
            placeholder="例如：提交前必须运行 just check；新建票据需关联对应模块标签..."
            :ui="{ base: 'text-base sm:text-sm font-mono' }"
            class="w-full"
          />
        </UFormField>

        <div
          v-if="project.effectiveAgentInstructions && project.effectiveAgentInstructions.trim() !== form.agentInstructions.trim()"
          class="space-y-1.5 rounded-lg border border-default bg-elevated/30 px-3.5 py-2.5"
        >
          <div class="flex items-center gap-1.5 text-xs font-medium text-muted">
            <UIcon name="i-lucide-bot" class="size-3.5 shrink-0" />
            <span>继承后的有效指令预览（已保存，含父项目拼接）</span>
          </div>
          <pre class="max-h-40 overflow-y-auto whitespace-pre-wrap break-words font-mono text-xs text-default">{{ project.effectiveAgentInstructions }}</pre>
        </div>
      </section>

      <!-- 可见范围摘要与当前工作流指引 -->
      <section class="space-y-3 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div class="flex flex-wrap items-center justify-between gap-2 rounded-lg bg-elevated/30 px-3.5 py-2.5">
          <div class="flex min-w-0 flex-wrap items-center gap-2">
            <span class="text-xs font-medium text-default">可见范围</span>
            <UBadge v-if="visibilityMeta" :color="visibilityMeta.color" variant="subtle" size="xs">
              {{ visibilityMeta.shortLabel }}
            </UBadge>
            <span v-if="visibilityMeta" class="text-xs text-muted">
              {{ visibilityMeta.desc }}
            </span>
          </div>
          <UButton
            size="xs"
            color="neutral"
            variant="soft"
            icon="i-lucide-shield"
            label="前往共享与授权修改"
            :to="getProjectAccessSettingsPath(project.id, ws.activeWorkspaceId.value)"
          />
        </div>

        <div class="flex flex-wrap items-center justify-between gap-2 rounded-lg bg-elevated/30 px-3.5 py-2.5">
          <div class="flex flex-wrap items-center gap-2 min-w-0">
            <span class="text-xs font-medium text-default">
              当前工作流：{{ effectivePreviewWorkflow?.name || '默认方案' }}
            </span>
            <UBadge :color="workflowIsOverridden ? 'primary' : 'neutral'" variant="subtle" size="xs">
              {{ workflowIsOverridden ? '已套用模板' : '继承默认' }}
            </UBadge>
            <UBadge v-if="effectivePreviewWorkflow?.strictTransitions" color="warning" variant="subtle" size="xs">
              严格流转
            </UBadge>
          </div>
          <UButton
            size="xs"
            color="neutral"
            variant="soft"
            icon="i-lucide-git-branch"
            label="切换工作流模板"
            :to="getProjectWorkflowSettingsPath(project.id)"
          />
        </div>

        <div class="flex flex-wrap items-center justify-end gap-2 border-t border-default/60 pt-4">
          <UButton
            v-if="isDirty"
            color="neutral"
            variant="ghost"
            size="sm"
            label="重置"
            :disabled="saving"
            @click="resetForm"
          />
          <UButton
            type="submit"
            color="primary"
            size="sm"
            label="保存设置"
            :loading="saving"
            :disabled="!isDirty || !form.name.trim()"
          />
        </div>
      </section>
    </form>
  </ProjectSettingsShell>
</template>
