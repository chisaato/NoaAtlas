<script setup lang="ts">
import {
  PROJECT_PERMISSION_SCHEME_INHERIT_VALUE,
  type PermissionSchemeItem,
  type ProjectItem
} from '~/types/atlas'

const props = defineProps<{
  project: ProjectItem
  schemes: PermissionSchemeItem[]
  canEdit: boolean
}>()

const emit = defineEmits<{
  updated: []
}>()

const api = useAtlasApi()
const toast = useToast()

const selectedSchemeValue = ref<string>(PROJECT_PERMISSION_SCHEME_INHERIT_VALUE)
const saving = ref(false)

watch(
  () => props.project.permissionSchemeId,
  (val) => {
    selectedSchemeValue.value = val ?? PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
  },
  { immediate: true }
)

const schemeOptions = computed(() => [
  {
    label: '继承父项目 / 工作区默认方案',
    value: PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
  },
  ...props.schemes.map(s => ({
    label: s.isDefaultForWorkspace
      ? `${s.name}（工作区默认）`
      : s.isSystem
        ? `${s.name}（系统预设）`
        : s.name,
    value: s.id
  }))
])

const isDirty = computed(() => {
  const current = props.project.permissionSchemeId ?? PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
  return selectedSchemeValue.value !== current
})

async function handleSaveScheme() {
  if (!props.canEdit || saving.value) return
  saving.value = true
  try {
    const targetId = selectedSchemeValue.value === PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
      ? null
      : selectedSchemeValue.value
    const res = await api.setProjectPermissionScheme(props.project.id, targetId)
    toast.add({
      title: `已更新权限方案，当前生效：${res.effectivePermissionSchemeName}`,
      color: 'success'
    })
    emit('updated')
  } catch (err) {
    toast.add({
      title: '更新项目权限方案失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <section class="space-y-3 border-b border-default/60 pb-5">
    <div class="min-w-0 space-y-1">
      <div class="flex flex-wrap items-center gap-2">
        <h2 class="text-sm font-semibold text-default">项目权限方案</h2>
        <UBadge color="info" variant="subtle" size="xs">
          当前生效：{{ project.effectivePermissionSchemeName || '标准团队方案' }}
        </UBadge>
      </div>
      <p class="text-xs text-muted">
        项目可显式绑定一套工作区权限方案，或自动沿父项目 / 工作区默认方案继承。
      </p>
    </div>

    <UAlert
      v-if="project.visibility === 'Private'"
      color="warning"
      variant="subtle"
      icon="i-lucide-shield-alert"
      title="当前项目为「仅自己可见 (Private)」，隐私硬护栏优先生效：除所有者外任何权限方案与个人覆盖均不会放行。"
    />

    <div class="flex flex-col gap-2 sm:flex-row sm:items-center">
      <USelect
        v-model="selectedSchemeValue"
        :items="schemeOptions"
        size="sm"
        :disabled="!canEdit || saving"
        class="w-full sm:max-w-md"
      />
      <UButton
        v-if="canEdit"
        size="sm"
        color="primary"
        variant="soft"
        label="保存方案"
        :loading="saving"
        :disabled="!isDirty"
        class="shrink-0 justify-center"
        @click="handleSaveScheme"
      />
    </div>
  </section>
</template>
