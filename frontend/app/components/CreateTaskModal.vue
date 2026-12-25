<script setup lang="ts">
import type { CycleItem, ProjectItem } from '~/types/atlas'
import type { CreateTaskPayload } from '~/composables/useTaskComposer'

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
  create: [payload: CreateTaskPayload, done: (ok: boolean) => void]
}>()

const { initDraft, consumePreparedFlag, expandModalToPage } = useTaskComposer()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

watch(isOpen, (opened) => {
  if (!opened) return
  if (consumePreparedFlag()) return
  initDraft({
    projectId: props.defaultProjectId ?? props.projects.find(p => !p.isImplicit)?.id ?? props.projects[0]?.id,
    cycleId: props.defaultCycleId
  })
})

function handleExpand() {
  expandModalToPage(isOpen)
}

function handleCreate(payload: CreateTaskPayload, done: (ok: boolean) => void) {
  emit('create', payload, done)
}
</script>

<template>
  <UModal
    v-model:open="isOpen"
    title="新建任务"
    :ui="{
      content: 'sm:max-w-3xl lg:max-w-4xl max-h-[90dvh] flex flex-col',
      body: 'flex-1 min-h-0 flex flex-col overflow-hidden p-4 sm:p-6'
    }"
  >
    <template #body>
      <TaskComposer
        :projects="projects"
        :cycles="cycles"
        :submitting="submitting"
        variant="modal"
        show-expand
        @create="handleCreate"
        @cancel="isOpen = false"
        @expand="handleExpand"
      />
    </template>
  </UModal>
</template>
