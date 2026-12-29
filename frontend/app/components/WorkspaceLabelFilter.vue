<script setup lang="ts">
const ws = useAtlasWorkspace()

const selectedIds = computed<string[]>({
  get: () => ws.selectedLabelIds.value,
  set: (next: string[]) => {
    ws.selectedLabelIds.value = next
  }
})

const selectedLabels = computed(() => {
  const byId = new Map(ws.availableLabels.value.map(l => [l.id, l]))
  return selectedIds.value
    .map(id => byId.get(id))
    .filter((l): l is NonNullable<typeof l> => Boolean(l))
})

function removeLabel(id: string) {
  selectedIds.value = selectedIds.value.filter(x => x !== id)
}

function clearLabels() {
  selectedIds.value = []
}
</script>

<template>
  <div class="flex flex-wrap items-center gap-1.5 min-w-0">
    <TaskLabelPicker
      v-model="selectedIds"
      :labels="ws.availableLabels.value"
      :loading="ws.labelsLoading.value"
      allow-multiple-in-exclusive-group
      compact-trigger
      placeholder="标签"
    />
    <TaskLabelBadge
      v-for="label in selectedLabels"
      :key="label.id"
      :label="label"
      size="xs"
      removable
      @remove="removeLabel(label.id)"
    />
    <UButton
      v-if="selectedLabels.length > 1"
      size="xs"
      color="neutral"
      variant="ghost"
      label="清空标签"
      @click="clearLabels"
    />
  </div>
</template>
