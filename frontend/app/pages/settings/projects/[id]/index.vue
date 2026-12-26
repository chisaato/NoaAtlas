<script setup lang="ts">
import type { ProjectVisibility } from '~/types/atlas'
import {
  getProjectSettingsPath,
  isProjectPrefixOverridden,
  isProjectWorkflowOverridden,
  resolveProjectByParam
} from '~/utils/settingsNav'

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const routeParam = computed(() => String(route.params.id ?? ''))
const project = computed(() => resolveProjectByParam(ws.meta.value.projects, routeParam.value))

useHead({
  title: () => (project.value ? `常规与工作流 · ${project.value.name} · Noa.Atlas` : '项目设置 · Noa.Atlas')
})

const form = reactive({
  name: '',
  keyPrefix: '',
  description: '',
  workflowId: '__AUTO__',
  isImplicit: false,
  visibility: 'Private' as ProjectVisibility
})

const saving = ref(false)

const parentProject = computed(() => {
  const pid = project.value?.parentId
  if (!pid) return null
  return ws.meta.value.projects.find(p => p.id === pid) ?? null
})

function syncFormFromProject() {
  const current = project.value
  if (!current) return
  form.name = current.name
  form.keyPrefix = current.keyPrefix ?? ''
  form.description = current.description ?? ''
  form.workflowId = current.workflowId ?? '__AUTO__'
  form.isImplicit = current.isImplicit
  form.visibility = current.visibility
}

watch(
  [project, routeParam],
  ([current, raw]) => {
    if (!current) return
    if (raw && raw.toLowerCase() !== current.id.toLowerCase()) {
      void router.replace(getProjectSettingsPath(current.id))
      return
    }
    syncFormFromProject()
  },
  { immediate: true }
)

const isDirty = computed(() => {
  const current = project.value
  if (!current) return false
  return form.name.trim() !== current.name
    || form.keyPrefix.trim().toUpperCase() !== (current.keyPrefix ?? '').toUpperCase()
    || form.description.trim() !== (current.description ?? '')
    || form.workflowId !== (current.workflowId ?? '__AUTO__')
    || form.isImplicit !== current.isImplicit
    || form.visibility !== current.visibility
})

const prefixIsOverridden = computed(() =>
  isProjectPrefixOverridden({ keyPrefix: form.keyPrefix })
)

const workflowIsOverridden = computed(() =>
  isProjectWorkflowOverridden({ workflowId: form.workflowId === '__AUTO__' ? null : form.workflowId })
)

const workflowItems = computed(() => [
  {
    label: project.value?.parentId ? '继承父级项目工作流' : '继承工作区默认方案',
    value: '__AUTO__'
  },
  ...ws.meta.value.workflows.map(w => ({
    label: w.name,
    value: w.id
  }))
])

const selectedWorkflow = computed(() => {
  if (form.workflowId === '__AUTO__') return null
  return ws.meta.value.workflows.find(w => w.id === form.workflowId) ?? null
})

const visibilityItems: Array<{ label: string; value: ProjectVisibility }> = [
  { label: '仅自己可见 (Private)', value: 'Private' },
  { label: '按授权树共享 (Shared)', value: 'Shared' },
  { label: '工作区成员可见 (Workspace)', value: 'Workspace' }
]

const visibilityHint = computed(() => {
  if (form.visibility === 'Private') {
    return '仅项目所有者与显式授权成员可见；在「共享与授权」中添加 ACL 后会自动切换为「按授权树共享」。'
  }
  if (form.visibility === 'Shared') {
    return '项目所有者与命中授权树的成员可访问，权限会沿子项目向下继承。'
  }
  return '当前工作区内的所有成员均可浏览此项目。'
})

function resetForm() {
  syncFormFromProject()
}

async function handleSave() {
  const current = project.value
  if (!current || !form.name.trim()) return

  saving.value = true
  try {
    const trimmedPrefix = form.keyPrefix.trim().toUpperCase()
    await api.updateProject(current.id, {
      name: form.name.trim(),
      description: form.description.trim(),
      keyPrefix: trimmedPrefix || undefined,
      clearKeyPrefix: !trimmedPrefix,
      isImplicit: form.isImplicit,
      visibility: form.visibility,
      workflowId: form.workflowId === '__AUTO__' ? undefined : form.workflowId
    })
    await ws.refreshMetadata()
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
  <ProjectSettingsShell :project="project" title="常规与工作流">
    <form v-if="project" class="space-y-6" @submit.prevent="handleSave">
      <!-- 基本信息 -->
      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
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

      <!-- 工作流方案与继承/覆写语义 -->
      <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
        <div class="flex flex-wrap items-start justify-between gap-2">
          <div>
            <h2 class="text-sm font-semibold text-default">工作流与状态流转</h2>
            <p class="mt-0.5 text-xs text-muted">
              默认沿用工作区或父级项目方案；需要特殊流程时可在此为当前项目独立覆写。
            </p>
          </div>
          <UBadge
            :color="workflowIsOverridden ? 'primary' : 'neutral'"
            variant="subtle"
            size="xs"
          >
            {{ workflowIsOverridden ? '项目级覆写' : '继承工作区 / 父级默认' }}
          </UBadge>
        </div>

        <div class="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <UFormField label="工作流方案">
            <USelect v-model="form.workflowId" :items="workflowItems" class="w-full" />
          </UFormField>

          <UFormField label="可见范围" :help="visibilityHint">
            <USelect v-model="form.visibility" :items="visibilityItems" class="w-full" />
          </UFormField>
        </div>

        <div
          v-if="selectedWorkflow && selectedWorkflow.states.length > 0"
          class="flex flex-wrap items-center gap-2 rounded-lg border border-default bg-default px-3 py-2.5"
        >
          <span class="text-xs text-muted">状态流转：</span>
          <div
            v-for="st in selectedWorkflow.states"
            :key="st.id"
            class="inline-flex items-center gap-1.5 rounded-full border border-default bg-elevated/40 px-2.5 py-0.5 text-xs text-default"
          >
            <span class="size-2 shrink-0 rounded-full" :style="{ backgroundColor: st.color }" />
            <span>{{ st.name }}</span>
          </div>
        </div>
        <p v-else class="rounded-lg border border-default bg-default px-3 py-2.5 text-xs text-muted">
          当前项目沿用工作区 / 父级默认工作流方案；选择具体方案后即可在此处覆写并预览状态流转。
        </p>

        <div class="flex flex-wrap items-center justify-end gap-2 border-t border-default pt-4">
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
