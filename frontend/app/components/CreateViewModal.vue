<script setup lang="ts">
const props = defineProps<{
  open: boolean
  initialJql?: string
  submitting?: boolean
  errorMessage?: string | null
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  create: [payload: { name: string; jql: string }]
}>()

const isOpen = computed({
  get: () => props.open,
  set: (v: boolean) => emit('update:open', v)
})

const name = ref('')
const jql = ref('')

const presets = [
  { label: '未完结', query: 'category != Closed' },
  { label: '高优与紧急', query: 'priority in (Urgent, High) AND category != Closed' },
  { label: '可推进 (Ready)', query: 'isReady()' },
  { label: '仅进行中', query: 'category = Active' }
]

watch(isOpen, (opened) => {
  if (!opened) return
  name.value = ''
  jql.value = props.initialJql?.trim() ?? ''
})

function applyPreset(query: string) {
  jql.value = query
}

function submit() {
  if (!name.value.trim() || props.submitting) return
  emit('create', {
    name: name.value.trim(),
    jql: jql.value.trim()
  })
}
</script>

<template>
  <UModal v-model:open="isOpen" title="新建视图过滤器" :ui="{ content: 'sm:max-w-lg' }">
    <template #body>
      <form class="space-y-4" @submit.prevent="submit">
        <UFormField label="名称" required>
          <UInput
            v-model="name"
            autofocus
            placeholder="例如：高优未完结 / 本周可推进"
            class="w-full"
          />
        </UFormField>

        <div class="space-y-2">
          <div class="text-xs font-medium text-default">常用过滤模板</div>
          <div class="flex flex-wrap gap-1.5">
            <UButton
              v-for="p in presets"
              :key="p.label"
              size="xs"
              color="neutral"
              variant="outline"
              :label="p.label"
              @click="applyPreset(p.query)"
            />
          </div>
        </div>

        <UFormField label="过滤条件 (JQL)">
          <UTextarea
            v-model="jql"
            :rows="2"
            placeholder="例如: category != Closed AND priority in (Urgent, High)"
            class="w-full font-mono"
          />
        </UFormField>

        <UAlert
          v-if="errorMessage"
          color="error"
          variant="subtle"
          :title="errorMessage"
          icon="i-lucide-alert-circle"
        />

        <div class="flex justify-end gap-2 pt-1">
          <UButton color="neutral" variant="ghost" label="取消" @click="isOpen = false" />
          <UButton
            type="submit"
            color="primary"
            :loading="submitting"
            :disabled="!name.trim()"
            label="保存视图"
          />
        </div>
      </form>
    </template>
  </UModal>
</template>
