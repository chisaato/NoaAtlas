<script setup lang="ts">
import {
  PROJECT_PARENT_ROOT_VALUE,
  PROJECT_VISIBILITY_OPTIONS,
  PROJECT_WORKFLOW_INHERIT_VALUE,
  type ProjectItem,
  type ProjectVisibility,
  type WorkflowItem
} from '~/types/atlas'

const props = defineProps<{
  open: boolean
  projects: ProjectItem[]
  workflows: WorkflowItem[]
  submitting?: boolean
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  create: [payload: {
    name: string
    keyPrefix?: string | null
    description?: string | null
    parentId?: string | null
    workflowId?: string | null
    isImplicit: boolean
    visibility: ProjectVisibility
  }]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const form = reactive({
  name: '',
  keyPrefix: '',
  description: '',
  parentId: PROJECT_PARENT_ROOT_VALUE as string,
  workflowId: PROJECT_WORKFLOW_INHERIT_VALUE as string,
  isImplicit: false,
  visibility: 'Private' as ProjectVisibility
})

watch(
  () => props.open,
  (opened) => {
    if (!opened) return
    form.name = ''
    form.keyPrefix = ''
    form.description = ''
    form.parentId = PROJECT_PARENT_ROOT_VALUE
    form.workflowId = PROJECT_WORKFLOW_INHERIT_VALUE
    form.isImplicit = false
    form.visibility = 'Private'
  }
)

const parentItems = computed(() => [
  { label: '顶层项目（无父级）', value: PROJECT_PARENT_ROOT_VALUE },
  ...props.projects.map(p => ({
    label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
    value: p.id
  }))
])

const workflowItems = computed(() => [
  { label: form.parentId !== PROJECT_PARENT_ROOT_VALUE ? '继承父级项目工作流' : '按类型默认匹配', value: PROJECT_WORKFLOW_INHERIT_VALUE },
  ...props.workflows.map(w => ({
    label: w.name,
    value: w.id
  }))
])

const visibilityItems = PROJECT_VISIBILITY_OPTIONS

function submit() {
  if (!form.name.trim()) return

  emit('create', {
    name: form.name.trim(),
    keyPrefix: form.keyPrefix.trim() ? form.keyPrefix.trim().toUpperCase() : null,
    description: form.description.trim() || null,
    parentId: form.parentId === PROJECT_PARENT_ROOT_VALUE ? null : form.parentId,
    workflowId: form.workflowId === PROJECT_WORKFLOW_INHERIT_VALUE ? null : form.workflowId,
    isImplicit: form.isImplicit,
    visibility: form.visibility
  })
}
</script>

<template>
  <UModal v-model:open="isOpen" title="新建项目">
    <template #body>
      <form class="space-y-4" @submit.prevent="submit">
        <div class="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <UFormField label="项目名称" required>
            <UInput
              v-model="form.name"
              placeholder="例如：核心引擎 / 家庭清单"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </UFormField>

          <UFormField label="短前缀（可留空继承或使用 #数字）">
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

        <div class="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <UFormField label="父级项目">
            <USelect v-model="form.parentId" :items="parentItems" class="w-full" />
          </UFormField>

          <UFormField label="工作流方案">
            <USelect v-model="form.workflowId" :items="workflowItems" class="w-full" />
          </UFormField>

          <UFormField label="可见范围">
            <USelect v-model="form.visibility" :items="visibilityItems" class="w-full" />
          </UFormField>
        </div>

        <UFormField label="描述">
          <UTextarea
            v-model="form.description"
            :rows="2"
            placeholder="可选说明..."
            :ui="{ base: 'text-base sm:text-sm' }"
            class="w-full"
          />
        </UFormField>

        <UCheckbox v-model="form.isImplicit" label="标记为个人隐性速记本（不参与正式工程视图，除非显式筛选）" />

        <div class="flex justify-end gap-2 pt-2">
          <UButton color="neutral" variant="ghost" label="取消" @click="isOpen = false" />
          <UButton type="submit" color="primary" :loading="submitting" :disabled="!form.name.trim()" label="创建项目" />
        </div>
      </form>
    </template>
  </UModal>
</template>
