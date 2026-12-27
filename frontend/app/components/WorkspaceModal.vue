<script setup lang="ts">
import type { WorkspaceItem } from '~/types/atlas'

const props = defineProps<{
  open: boolean
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  created: [workspace: WorkspaceItem]
}>()

const api = useAtlasApi()
const toast = useToast()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const form = reactive({
  name: '',
  description: ''
})

const saving = ref(false)

watch(
  () => props.open,
  (opened) => {
    if (!opened) return
    form.name = ''
    form.description = ''
  }
)

async function handleSubmit() {
  if (!form.name.trim()) return

  saving.value = true
  try {
    const created = await api.createWorkspace({
      name: form.name.trim(),
      description: form.description.trim() || null
    })
    toast.add({ title: `已创建工作区「${created.name}」`, color: 'success' })
    isOpen.value = false
    emit('created', created)
  } catch (err) {
    toast.add({
      title: '创建工作区失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UModal v-model:open="isOpen" title="新建工作区" :ui="{ content: 'sm:max-w-lg' }">
    <template #body>
      <form class="space-y-3.5" @submit.prevent="handleSubmit">
        <UFormField label="工作区名称" required help="工作区名称仅用于展示，允许重名。">
          <UInput
            v-model="form.name"
            placeholder="例如：研发团队 / 个人事务"
            :ui="{ base: 'text-base sm:text-sm' }"
            class="w-full"
          />
        </UFormField>

        <UFormField label="描述">
          <UTextarea
            v-model="form.description"
            :rows="2"
            placeholder="可选说明..."
            :ui="{ base: 'text-base sm:text-sm' }"
            class="w-full"
          />
        </UFormField>

        <div class="flex flex-col gap-2 pt-1 sm:flex-row sm:justify-end">
          <UButton
            color="neutral"
            variant="ghost"
            label="取消"
            class="justify-center"
            @click="isOpen = false"
          />
          <UButton
            type="submit"
            color="primary"
            :loading="saving"
            :disabled="!form.name.trim()"
            label="创建并切换"
            class="justify-center"
          />
        </div>
      </form>
    </template>
  </UModal>
</template>
