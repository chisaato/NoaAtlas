<script setup lang="ts">
import { PRIORITY_META, type CycleItem, type ProjectItem, type TaskPriority } from '~/types/atlas'

const props = defineProps<{
  open: boolean
  projects: ProjectItem[]
  cycles: CycleItem[]
  defaultProjectId?: string
  defaultCycleId?: string
  submitting?: boolean
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  create: [payload: {
    title: string
    projectId?: string
    priority: TaskPriority
    cycleId?: string
    emoji?: string
    descriptionMd?: string
  }]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const title = ref('')
const descriptionMd = ref('')
const projectId = ref('')
const priority = ref<TaskPriority>('Medium')
const cycleId = ref('__NONE__')
const emoji = ref('__NONE__')

const projectItems = computed(() =>
  props.projects.map(p => ({
    label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
    value: p.id
  }))
)

const cycleItems = computed(() => [
  { label: '不加入 Cycle', value: '__NONE__' },
  ...props.cycles.map(c => ({ label: c.name, value: c.id }))
])

const priorityItems = (['Urgent', 'High', 'Medium', 'Low', 'None'] as TaskPriority[]).map(p => ({
  label: PRIORITY_META[p].label,
  value: p,
  icon: PRIORITY_META[p].icon
}))

const emojiOptions = [
  { label: '无', value: '__NONE__' },
  ...['⚡', '💡', '🏠', '🐛', '📌', '🔌', '🎯'].map(e => ({
    label: e,
    value: e
  }))
]

watch(isOpen, (opened) => {
  if (!opened) return
  title.value = ''
  descriptionMd.value = ''
  projectId.value = props.defaultProjectId ?? props.projects[0]?.id ?? ''
  priority.value = 'Medium'
  cycleId.value = props.defaultCycleId ?? '__NONE__'
  emoji.value = '__NONE__'
})

function submit() {
  if (!title.value.trim() || props.submitting) return
  emit('create', {
    title: title.value.trim(),
    projectId: projectId.value || undefined,
    priority: priority.value,
    cycleId: cycleId.value === '__NONE__' ? undefined : cycleId.value,
    emoji: emoji.value === '__NONE__' ? undefined : emoji.value,
    descriptionMd: descriptionMd.value.trim() || undefined
  })
}
</script>

<template>
  <UModal v-model:open="isOpen" title="新建任务" :ui="{ content: 'sm:max-w-xl' }">
    <template #body>
      <form class="space-y-4" @submit.prevent="submit">
        <div class="flex items-center gap-2">
          <USelect
            v-model="emoji"
            :items="emojiOptions"
            size="sm"
            class="w-20 shrink-0"
            aria-label="图标"
          />
          <UInput
            v-model="title"
            autofocus
            size="md"
            placeholder="输入任务标题..."
            class="flex-1"
          />
        </div>

        <UFormField label="补充说明">
          <UTextarea
            v-model="descriptionMd"
            :rows="3"
            placeholder="可选，支持 Markdown 与 #编号 引用"
            class="w-full"
          />
        </UFormField>

        <div class="grid grid-cols-1 sm:grid-cols-3 gap-3">
          <UFormField label="所属项目">
            <USelect v-model="projectId" :items="projectItems" size="sm" class="w-full" />
          </UFormField>

          <UFormField label="优先级">
            <USelect v-model="priority" :items="priorityItems" size="sm" class="w-full" />
          </UFormField>

          <UFormField label="加入 Cycle">
            <USelect v-model="cycleId" :items="cycleItems" size="sm" class="w-full" />
          </UFormField>
        </div>

        <div class="flex justify-end gap-2 pt-1">
          <UButton color="neutral" variant="ghost" label="取消" @click="isOpen = false" />
          <UButton
            type="submit"
            color="primary"
            :loading="submitting"
            :disabled="!title.trim()"
            label="创建任务"
          />
        </div>
      </form>
    </template>
  </UModal>
</template>
