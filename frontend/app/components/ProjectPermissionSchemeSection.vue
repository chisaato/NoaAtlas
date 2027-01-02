<script setup lang="ts">
import {
  PROJECT_PERMISSION_SCHEME_INHERIT_VALUE,
  PROJECT_VISIBILITY_META,
  PROJECT_VISIBILITY_OPTIONS,
  type PermissionSchemeItem,
  type ProjectItem,
  type ProjectVisibility
} from '~/types/atlas'
import { isOfflineNow } from '~/composables/useOfflineSync'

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

const selectedVisibility = ref<ProjectVisibility>(props.project.visibility)
const selectedSchemeValue = ref<string>(props.project.permissionSchemeId ?? PROJECT_PERMISSION_SCHEME_INHERIT_VALUE)
const saving = ref(false)

watch(
  () => [props.project.id, props.project.visibility, props.project.permissionSchemeId] as const,
  ([, visibility, schemeId]) => {
    selectedVisibility.value = visibility
    selectedSchemeValue.value = schemeId ?? PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
  },
  { immediate: true }
)

const visibilityMeta = PROJECT_VISIBILITY_META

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

const visibilityDirty = computed(() => selectedVisibility.value !== props.project.visibility)

const schemeDirty = computed(() => {
  const current = props.project.permissionSchemeId ?? PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
  return selectedSchemeValue.value !== current
})

const isDirty = computed(() => visibilityDirty.value || schemeDirty.value)

function resetPolicy() {
  selectedVisibility.value = props.project.visibility
  selectedSchemeValue.value = props.project.permissionSchemeId ?? PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
}

async function handleSavePolicy() {
  if (!props.canEdit || !isDirty.value || saving.value) return
  if (isOfflineNow()) {
    useOfflineSync().notifyOnlineRequired('修改访问策略')
    return
  }
  saving.value = true
  try {
    if (visibilityDirty.value) {
      await api.updateProject(props.project.id, {
        visibility: selectedVisibility.value
      })
    }
    if (schemeDirty.value) {
      const targetId = selectedSchemeValue.value === PROJECT_PERMISSION_SCHEME_INHERIT_VALUE
        ? null
        : selectedSchemeValue.value
      await api.setProjectPermissionScheme(props.project.id, targetId)
    }
    toast.add({
      title: '已保存访问策略',
      color: 'success'
    })
    emit('updated')
  } catch (err) {
    toast.add({
      title: '保存访问策略失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <section class="space-y-4 border-b border-default/60 pb-6">
    <div class="flex flex-wrap items-center gap-2">
      <h2 class="text-sm font-semibold text-default">访问策略</h2>
      <UBadge :color="visibilityMeta[project.visibility].color" variant="subtle" size="xs">
        {{ visibilityMeta[project.visibility].shortLabel }}
      </UBadge>
    </div>

    <div class="grid grid-cols-1 gap-4 sm:grid-cols-2">
      <UFormField label="可见范围">
        <USelect
          v-model="selectedVisibility"
          :items="PROJECT_VISIBILITY_OPTIONS"
          size="sm"
          :disabled="!canEdit || saving"
          class="w-full"
        />
        <p class="mt-1.5 text-xs text-muted">
          {{ visibilityMeta[selectedVisibility].desc }}
        </p>
      </UFormField>

      <UFormField label="权限方案">
        <USelect
          v-model="selectedSchemeValue"
          :items="schemeOptions"
          size="sm"
          :disabled="!canEdit || saving"
          class="w-full"
        />
        <p class="mt-1.5 text-xs text-muted">
          当前生效：{{ project.effectivePermissionSchemeName || '标准团队方案' }}
        </p>
      </UFormField>
    </div>

    <UAlert
      v-if="selectedVisibility === 'Private'"
      color="warning"
      variant="subtle"
      icon="i-lucide-shield-alert"
      title="仅自己可见时，除项目所有者外，所有权限方案与个人特例均不会生效。"
    />

    <div v-if="canEdit" class="flex items-center justify-end gap-2 pt-1">
      <UButton
        v-if="isDirty"
        size="sm"
        color="neutral"
        variant="ghost"
        label="重置"
        :disabled="saving"
        @click="resetPolicy"
      />
      <UButton
        size="sm"
        color="primary"
        :variant="isDirty ? 'solid' : 'soft'"
        label="保存策略"
        :loading="saving"
        :disabled="!isDirty"
        @click="handleSavePolicy"
      />
    </div>
  </section>
</template>
