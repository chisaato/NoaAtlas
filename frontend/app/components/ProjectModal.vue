<script setup lang="ts">
import type {
  AclRole,
  PrincipalItem,
  ProjectAclItem,
  ProjectItem,
  ProjectVisibility,
  WorkflowItem
} from '~/types/atlas'

const props = defineProps<{
  open: boolean
  mode: 'create' | 'edit'
  project: ProjectItem | null
  projects: ProjectItem[]
  workflows: WorkflowItem[]
  principals: PrincipalItem[]
  aclEntries: ProjectAclItem[]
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
  update: [id: string, payload: {
    name?: string
    description?: string
    keyPrefix?: string
    clearKeyPrefix?: boolean
    isImplicit?: boolean
    visibility?: ProjectVisibility
    workflowId?: string
  }]
  upsertAcl: [projectId: string, principalId: string, role: AclRole]
  deleteAcl: [projectId: string, principalId: string]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const form = reactive({
  name: '',
  keyPrefix: '',
  description: '',
  parentId: '__ROOT__',
  workflowId: '__AUTO__',
  isImplicit: false,
  visibility: 'Private' as ProjectVisibility
})

const aclPrincipalId = ref('')
const aclRole = ref<AclRole>('Member')

watch(
  () => [props.open, props.mode, props.project] as const,
  ([opened, mode, proj]) => {
    if (!opened) return
    if (mode === 'edit' && proj) {
      form.name = proj.name
      form.keyPrefix = proj.keyPrefix ?? ''
      form.description = proj.description ?? ''
      form.parentId = proj.parentId ?? '__ROOT__'
      form.workflowId = proj.workflowId ?? '__AUTO__'
      form.isImplicit = proj.isImplicit
      form.visibility = proj.visibility
    } else {
      form.name = ''
      form.keyPrefix = ''
      form.description = ''
      form.parentId = '__ROOT__'
      form.workflowId = '__AUTO__'
      form.isImplicit = false
      form.visibility = 'Private'
    }
    aclPrincipalId.value = ''
    aclRole.value = 'Member'
  }
)

const parentItems = computed(() => [
  { label: '顶层项目（无父级）', value: '__ROOT__' },
  ...props.projects
    .filter(p => p.id !== props.project?.id)
    .map(p => ({
      label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
      value: p.id
    }))
])

const workflowItems = computed(() => [
  { label: form.parentId !== '__ROOT__' ? '继承父级项目工作流' : '按类型默认匹配', value: '__AUTO__' },
  ...props.workflows.map(w => ({
    label: w.name,
    value: w.id
  }))
])

const visibilityItems: Array<{ label: string; value: ProjectVisibility }> = [
  { label: '仅自己可见 (Private)', value: 'Private' },
  { label: '按授权树共享 (Shared)', value: 'Shared' },
  { label: '工作区成员可见 (Workspace)', value: 'Workspace' }
]

const principalItems = computed(() =>
  props.principals
    .filter(p => p.id !== props.project?.ownerPrincipalId)
    .map(p => ({
      label: p.kind === 'Agent' ? `${p.displayName} (Agent)` : p.displayName,
      value: p.id
    }))
)

const roleItems: Array<{ label: string; value: AclRole }> = [
  { label: '只读 (Viewer)', value: 'Viewer' },
  { label: '协作 (Member)', value: 'Member' },
  { label: '管理 (Admin)', value: 'Admin' }
]

function submit() {
  if (!form.name.trim()) return

  if (props.mode === 'create') {
    emit('create', {
      name: form.name.trim(),
      keyPrefix: form.keyPrefix.trim() ? form.keyPrefix.trim().toUpperCase() : null,
      description: form.description.trim() || null,
      parentId: form.parentId === '__ROOT__' ? null : form.parentId,
      workflowId: form.workflowId === '__AUTO__' ? null : form.workflowId,
      isImplicit: form.isImplicit,
      visibility: form.visibility
    })
  } else if (props.project) {
    emit('update', props.project.id, {
      name: form.name.trim(),
      description: form.description.trim(),
      keyPrefix: form.keyPrefix.trim() ? form.keyPrefix.trim().toUpperCase() : undefined,
      clearKeyPrefix: !form.keyPrefix.trim(),
      isImplicit: form.isImplicit,
      visibility: form.visibility,
      workflowId: form.workflowId === '__AUTO__' ? undefined : form.workflowId
    })
  }
}

function submitAcl() {
  if (!props.project || !aclPrincipalId.value) return
  emit('upsertAcl', props.project.id, aclPrincipalId.value, aclRole.value)
  aclPrincipalId.value = ''
}
</script>

<template>
  <UModal v-model:open="isOpen" :title="mode === 'create' ? '新建项目' : `项目设置 · ${project?.name ?? ''}`">
    <template #body>
      <form class="space-y-4" @submit.prevent="submit">
        <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <UFormField label="项目名称" required>
            <UInput v-model="form.name" placeholder="例如：核心引擎 / 家庭清单" class="w-full" />
          </UFormField>

          <UFormField label="短前缀（可留空继承或使用 #数字）">
            <UInput v-model="form.keyPrefix" placeholder="如 ATLAS、CORE" class="w-full font-mono uppercase" />
          </UFormField>
        </div>

        <div class="grid grid-cols-1 sm:grid-cols-2 gap-3">
          <UFormField v-if="mode === 'create'" label="父级项目">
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
          <UTextarea v-model="form.description" :rows="2" placeholder="可选说明..." class="w-full" />
        </UFormField>

        <UCheckbox v-model="form.isImplicit" label="标记为个人隐性速记本（不参与正式工程视图，除非显式筛选）" />

        <div v-if="mode === 'edit' && project" class="space-y-2.5 border-t border-default pt-3">
          <div class="text-xs font-semibold text-default">项目及子项目共享授权 (ACL)</div>

          <div v-if="aclEntries.length > 0" class="rounded-md border border-default divide-y divide-default">
            <div
              v-for="entry in aclEntries"
              :key="entry.id"
              class="flex items-center justify-between gap-2 px-3 py-1.5 text-xs"
            >
              <div class="flex items-center gap-1.5 min-w-0">
                <span class="font-medium text-default truncate">{{ entry.displayName }}</span>
                <UBadge v-if="entry.kind === 'Agent'" color="primary" variant="subtle" size="xs" class="shrink-0">Agent</UBadge>
              </div>
              <div class="flex items-center gap-2 shrink-0">
                <UBadge color="neutral" variant="soft" size="xs">{{ entry.role }}</UBadge>
                <UButton
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-x"
                  @click="emit('deleteAcl', project.id, entry.principalId)"
                />
              </div>
            </div>
          </div>

          <div class="flex flex-col sm:flex-row sm:items-center gap-2">
            <USelect
              v-model="aclPrincipalId"
              :items="principalItems"
              placeholder="选择成员或 Agent"
              size="xs"
              class="w-full sm:flex-1"
            />
            <div class="flex items-center gap-2 sm:shrink-0">
              <USelect v-model="aclRole" :items="roleItems" size="xs" class="flex-1 sm:w-32 sm:flex-none" />
              <UButton size="xs" color="neutral" variant="soft" label="授权" class="shrink-0" :disabled="!aclPrincipalId" @click="submitAcl" />
            </div>
          </div>
        </div>

        <div class="flex justify-end gap-2 pt-2">
          <UButton color="neutral" variant="ghost" label="取消" @click="isOpen = false" />
          <UButton type="submit" color="primary" :loading="submitting" :label="mode === 'create' ? '创建项目' : '保存设置'" />
        </div>
      </form>
    </template>
  </UModal>
</template>
