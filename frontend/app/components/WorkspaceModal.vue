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
  slug: '',
  description: ''
})

const saving = ref(false)

// 根据工作区名称生成可读的 Slug 建议
const suggestedSlug = computed(() => {
  const raw = form.name.trim().toLowerCase()
  if (!raw) return ''
  return raw
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 48)
})

watch(
  () => props.open,
  (opened) => {
    if (!opened) return
    form.name = ''
    form.slug = ''
    form.description = ''
  }
)

function applySuggestedSlug() {
  if (suggestedSlug.value) {
    form.slug = suggestedSlug.value
  }
}

async function handleSubmit() {
  if (!form.name.trim()) return

  saving.value = true
  try {
    const created = await api.createWorkspace({
      name: form.name.trim(),
      slug: form.slug.trim() || null,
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
  <UModal v-model:open="isOpen" title="新建工作区" :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <form class="space-y-3.5" @submit.prevent="handleSubmit">
        <div class="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <UFormField label="工作区名称" required>
            <UInput
              v-model="form.name"
              placeholder="例如：研发团队 / 个人事务"
              :ui="{ base: 'text-base sm:text-sm' }"
              class="w-full"
            />
          </UFormField>

          <UFormField label="Slug（URL 标识）">
            <div class="flex items-center gap-1.5">
              <UInput
                v-model="form.slug"
                :placeholder="suggestedSlug || '留空将自动生成'"
                autocorrect="off"
                autocapitalize="none"
                spellcheck="false"
                :ui="{ base: 'text-base sm:text-sm font-mono' }"
                class="min-w-0 flex-1"
              />
              <UButton
                v-if="suggestedSlug && !form.slug"
                size="xs"
                color="neutral"
                variant="soft"
                label="采用建议"
                class="shrink-0"
                @click="applySuggestedSlug"
              />
            </div>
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
