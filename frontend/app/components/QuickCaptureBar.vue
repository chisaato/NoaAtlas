<script setup lang="ts">
import type { ProjectItem } from '~/types/atlas'

const props = defineProps<{
  projects: ProjectItem[]
  defaultProjectId?: string
  activeCycleId?: string
  submitting?: boolean
}>()

const emit = defineEmits<{
  // done：父级确认创建结果后回调，成功才清空输入，失败时保留用户刚输入的标题
  submit: [
    payload: {
      title: string
      projectId?: string
      emoji?: string
      cycleId?: string
      continuousAdd: boolean
    },
    done: (ok: boolean) => void
  ]
}>()

const title = ref('')
const emoji = ref<string>('')
const continuousAdd = ref(false)
const selectedProjectId = ref<string | undefined>(props.defaultProjectId)
const inputRef = ref<HTMLInputElement | null>(null)

function focus() {
  inputRef.value?.focus()
}

defineExpose({
  focus
})

// 仅在“真正切换”作用域项目时同步：defaultProjectId 变为有效值才覆盖当前选择
watch(
  () => props.defaultProjectId,
  (defId) => {
    if (defId && props.projects.some(p => p.id === defId)) {
      selectedProjectId.value = defId
    }
  },
  { immediate: true }
)

// 项目列表刷新（如录入后 refreshAll）不覆盖用户已手动选择的项目，仅在当前选择失效时回退
watch(
  () => props.projects,
  (list) => {
    if (selectedProjectId.value && list.some(p => p.id === selectedProjectId.value)) {
      return
    }
    if (props.defaultProjectId && list.some(p => p.id === props.defaultProjectId)) {
      selectedProjectId.value = props.defaultProjectId
      return
    }
    const implicit = list.find(p => p.isImplicit)
    selectedProjectId.value = implicit?.id ?? list[0]?.id
  },
  { immediate: true }
)

const emojiOptions = ['', '⚡', '💡', '🏠', '🐛', '📌', '🔌', '🎯']

const projectItems = computed(() =>
  props.projects.map(p => ({
    label: p.keyPrefix ? `${p.keyPrefix} · ${p.name}` : p.name,
    value: p.id
  }))
)

const selectedProject = computed(() =>
  props.projects.find(p => p.id === selectedProjectId.value)
)

// 移动端窄屏隐藏项目下拉，用该简短标签提示当前归属项目（优先显示与任务编号一致的前缀）
const mobileProjectLabel = computed(() => {
  const p = selectedProject.value
  if (!p) return '选择项目'
  return p.effectivePrefix || p.keyPrefix || p.name
})

function handleSubmit() {
  const trimmed = title.value.trim()
  if (!trimmed || props.submitting) {
    return
  }
  const keepHere = continuousAdd.value

  emit(
    'submit',
    {
      title: trimmed,
      projectId: selectedProjectId.value,
      emoji: emoji.value || undefined,
      cycleId: props.activeCycleId,
      continuousAdd: keepHere
    },
    (ok: boolean) => {
      // 创建成功才清空；若用户在请求期间已输入新内容，则保留新输入
      if (ok && title.value.trim() === trimmed) {
        title.value = ''
        emoji.value = ''
        if (keepHere) {
          nextTick(() => focus())
        }
      }
    }
  )
}

function onTitleKeydown(e: KeyboardEvent) {
  // 输入法组合中的回车（如中文选词确认）不触发提交
  if (e.isComposing || e.keyCode === 229) return
  e.preventDefault()
  handleSubmit()
}
</script>

<template>
  <form
    class="flex items-center gap-2 rounded-lg border border-default bg-elevated/60 px-2.5 py-1.5 focus-within:border-primary focus-within:ring-1 focus-within:ring-primary/30 transition-colors"
    @submit.prevent="handleSubmit"
  >
    <UPopover :content="{ align: 'start' }">
      <UButton
        type="button"
        color="neutral"
        variant="ghost"
        size="sm"
        class="shrink-0 min-h-10 min-w-10 sm:min-h-0 sm:min-w-0 sm:w-8 justify-center"
        :aria-label="emoji ? `当前标记 ${emoji}` : '选择标记'"
      >
        <span v-if="emoji" class="text-base leading-none">{{ emoji }}</span>
        <UIcon v-else name="i-lucide-smile-plus" class="size-4 text-muted" />
      </UButton>
      <template #content>
        <div class="flex items-center gap-1 p-1.5">
          <button
            v-for="opt in emojiOptions"
            :key="opt || 'none'"
            type="button"
            class="flex size-10 sm:size-7 items-center justify-center rounded text-base sm:text-sm hover:bg-elevated transition-colors"
            :class="{ 'bg-primary/15 text-primary': emoji === opt }"
            :aria-label="opt ? `标记为 ${opt}` : '清除标记'"
            @click="emoji = opt"
          >
            <span v-if="opt">{{ opt }}</span>
            <UIcon v-else name="i-lucide-ban" class="size-4 sm:size-3.5 text-muted" />
          </button>
        </div>
      </template>
    </UPopover>

    <input
      ref="inputRef"
      v-model="title"
      type="text"
      placeholder="快速记一条任务，回车即存..."
      class="min-w-0 flex-1 bg-transparent text-base sm:text-sm text-default placeholder:text-muted focus:outline-none"
      @keydown.enter.exact="onTitleKeydown"
    >

    <!-- 移动端（< sm）：隐藏完整下拉，改为可展开的归属项目提示与选单 -->
    <UPopover :content="{ align: 'end' }">
      <UButton
        type="button"
        color="neutral"
        variant="ghost"
        size="xs"
        icon="i-lucide-folder-kanban"
        :label="mobileProjectLabel"
        class="sm:hidden shrink-0 min-h-10 max-w-28 justify-start"
        :aria-label="`当前归属项目：${mobileProjectLabel}，点击切换`"
      />
      <template #content>
        <div class="max-w-64 space-y-0.5 p-1.5">
          <button
            v-for="item in projectItems"
            :key="item.value"
            type="button"
            class="flex w-full items-center gap-1.5 rounded px-2.5 py-2 sm:px-2 sm:py-1 text-left text-sm sm:text-xs hover:bg-elevated transition-colors"
            :class="{ 'bg-primary/10 text-primary': item.value === selectedProjectId }"
            @click="selectedProjectId = item.value"
          >
            <UIcon
              :name="item.value === selectedProjectId ? 'i-lucide-check' : 'i-lucide-folder'"
              class="size-3.5 shrink-0"
            />
            <span class="truncate">{{ item.label }}</span>
          </button>
        </div>
      </template>
    </UPopover>

    <div class="hidden sm:block w-40 shrink-0">
      <USelect
        v-model="selectedProjectId"
        :items="projectItems"
        size="xs"
        variant="soft"
        placeholder="选择项目"
        class="w-full"
      />
    </div>

    <UButton
      type="button"
      size="xs"
      :color="continuousAdd ? 'primary' : 'neutral'"
      :variant="continuousAdd ? 'soft' : 'ghost'"
      icon="i-lucide-repeat-2"
      :aria-pressed="continuousAdd"
      :aria-label="continuousAdd ? '已开启继续添加' : '开启继续添加'"
      class="shrink-0 min-h-10 min-w-10 sm:min-h-0 sm:min-w-0 justify-center"
      @click="continuousAdd = !continuousAdd"
    >
      <span class="hidden md:inline">继续添加</span>
    </UButton>

    <UButton
      type="submit"
      size="xs"
      color="primary"
      variant="soft"
      icon="i-lucide-corner-down-left"
      :loading="submitting"
      :disabled="!title.trim()"
      aria-label="录入任务"
      class="shrink-0 min-h-10 min-w-10 sm:min-h-0 sm:min-w-0 justify-center"
    >
      <span class="hidden sm:inline">录入</span>
    </UButton>
  </form>
</template>
