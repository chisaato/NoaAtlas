<script setup lang="ts">
const open = defineModel<boolean>('open', { required: true })

defineProps<{
  taskKey: string
}>()

const emit = defineEmits<{
  confirm: []
}>()

const cancelDeleteBtnRef = ref<{ $el?: HTMLElement } | HTMLElement | null>(null)

function focusCancelDelete(e: Event) {
  e.preventDefault()
  nextTick(() => {
    const raw = cancelDeleteBtnRef.value
    const el = raw && '$el' in raw ? raw.$el : raw
    if (el instanceof HTMLElement) {
      el.focus()
    }
  })
}
</script>

<template>
  <!-- 删除任务二次确认弹窗（默认聚焦取消按钮） -->
  <UModal
    v-model:open="open"
    title="删除任务"
    :content="{ onOpenAutoFocus: focusCancelDelete }"
  >
    <template #body>
      <p class="text-sm text-default leading-relaxed">
        确认删除任务 <span class="font-mono font-semibold">{{ taskKey }}</span>？该操作不可恢复。
      </p>
    </template>
    <template #footer>
      <div class="flex w-full justify-end gap-2">
        <UButton
          ref="cancelDeleteBtnRef"
          color="neutral"
          variant="ghost"
          label="取消"
          @click="open = false"
        />
        <UButton
          color="error"
          label="确认删除"
          @click="emit('confirm')"
        />
      </div>
    </template>
  </UModal>
</template>
