<script setup lang="ts">
const props = defineProps<{
  open: boolean
  submitting?: boolean
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  create: [payload: { name: string; goal?: string; isActive: boolean }]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const name = ref('')
const goal = ref('')
const isActive = ref(true)

watch(isOpen, (val) => {
  if (val) {
    name.value = ''
    goal.value = ''
    isActive.value = true
  }
})

function submit() {
  if (!name.value.trim()) return
  emit('create', {
    name: name.value.trim(),
    goal: goal.value.trim() || undefined,
    isActive: isActive.value
  })
}
</script>

<template>
  <UModal v-model:open="isOpen" title="新建全局 Cycle">
    <template #body>
      <form class="space-y-4" @submit.prevent="submit">
        <UFormField label="Cycle 名称" required>
          <UInput v-model="name" placeholder="例如：W01 核心闭环冲刺" class="w-full" />
        </UFormField>

        <UFormField label="周期目标">
          <UTextarea v-model="goal" :rows="2" placeholder="可选，可跨多个项目拉入任务..." class="w-full" />
        </UFormField>

        <UCheckbox v-model="isActive" label="设为当前活跃 Cycle" />

        <div class="flex justify-end gap-2 pt-2">
          <UButton color="neutral" variant="ghost" label="取消" @click="isOpen = false" />
          <UButton type="submit" color="primary" :loading="submitting" label="创建" />
        </div>
      </form>
    </template>
  </UModal>
</template>
