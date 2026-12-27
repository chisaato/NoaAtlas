<script setup lang="ts">
import {
  CATEGORY_META,
  getTaskRouteKey,
  normalizeTaskRouteParam,
  type StateCategory,
  type TaskDetail,
  type TaskLinkDirection
} from '~/types/atlas'
import { getLinkArrow } from '~/utils/taskLinks'

const CATEGORY_TEXT_CLASS: Record<StateCategory, string> = {
  Open: 'text-info',
  Active: 'text-warning',
  Closed: 'text-success'
}

const props = defineProps<{
  task: TaskDetail
  detailPending: boolean
  onlineRestricted: boolean
  linkOptionItems: Array<{ label: string; value: string }>
  linkableTaskItems: Array<{ label: string; value: string }>
  childTitleDraft: string
  linkOptionValue: string
  linkTargetKey: string
  linkSubmitting: boolean
  collapsed: boolean
  showAddChildForm: boolean
  showAddLinkForm: boolean
}>()

const emit = defineEmits<{
  'update:childTitleDraft': [value: string]
  'update:linkOptionValue': [value: string]
  'update:linkTargetKey': [value: string]
  'update:collapsed': [value: boolean]
  'update:showAddChildForm': [value: boolean]
  'update:showAddLinkForm': [value: boolean]
  submitChild: []
  submitLink: []
  removeLink: [sourceKey: string, targetKey: string, options: { linkTypeKey: string; direction: TaskLinkDirection }]
  navigateTask: [idOrKey: string]
}>()

const completedChildrenCount = computed(() =>
  props.task.children.filter(c => c.stateCategory === 'Closed').length
)

const displayLinks = computed(() =>
  props.task.links.map((link, idx) => {
    const isSource = link.sourceTaskId === props.task.id
    const counterpartTaskId = link.counterpartTaskId || (isSource ? link.targetTaskId : link.sourceTaskId)
    const counterpartKey = link.counterpartKey || (isSource ? link.targetKey : link.sourceKey)
    const counterpartTitle = link.counterpartTitle || (isSource ? link.targetTitle : link.sourceTitle)
    const categoryMeta = link.counterpartCategory ? CATEGORY_META[link.counterpartCategory] : undefined
    return {
      key: `${link.sourceTaskId}-${link.targetTaskId}-${link.linkTypeKey}-${idx}`,
      link,
      counterpartTaskId,
      counterpartKey,
      counterpartRouteKey: normalizeTaskRouteParam(counterpartKey),
      counterpartTitle,
      arrow: getLinkArrow(link.direction),
      categoryMeta,
      categoryTextClass: link.counterpartCategory ? CATEGORY_TEXT_CLASS[link.counterpartCategory] : ''
    }
  })
)

const hasRelationsContent = computed(() =>
  props.detailPending
  || props.task.children.length > 0
  || props.task.links.length > 0
  || props.showAddChildForm
  || props.showAddLinkForm
)

function openAddChild() {
  emit('update:collapsed', false)
  emit('update:showAddChildForm', true)
}

function openAddLink() {
  emit('update:collapsed', false)
  emit('update:showAddLinkForm', true)
}
</script>

<template>
  <div
    v-if="hasRelationsContent"
    class="border-t border-default/60 pt-5 space-y-2.5"
    :aria-busy="detailPending ? 'true' : undefined"
  >
    <div class="flex items-center justify-between gap-2">
      <button
        type="button"
        class="inline-flex items-center gap-2 text-xs font-medium text-muted hover:text-default transition-colors"
        @click="emit('update:collapsed', !collapsed)"
      >
        <UIcon
          :name="collapsed ? 'i-lucide-chevron-right' : 'i-lucide-chevron-down'"
          class="size-3.5"
        />
        <span>子任务与关联</span>
        <span v-if="!detailPending && task.children.length > 0" class="font-mono text-xs text-muted tabular-nums">
          子任务 {{ completedChildrenCount }}/{{ task.children.length }}
        </span>
        <span v-if="!detailPending && task.links.length > 0" class="font-mono text-xs text-muted tabular-nums">
          关联 {{ task.links.length }}
        </span>
      </button>

      <div class="flex items-center gap-1">
        <UButton
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-plus"
          label="子任务"
          @click="openAddChild"
        />
        <UButton
          size="xs"
          color="neutral"
          variant="ghost"
          icon="i-lucide-link-2"
          label="关联"
          :disabled="onlineRestricted"
          @click="openAddLink"
        />
      </div>
    </div>

    <div v-if="!collapsed" class="space-y-2">
      <div v-if="detailPending" class="space-y-2" aria-busy="true">
        <USkeleton class="h-9 w-full rounded-lg motion-reduce:animate-none" />
        <USkeleton class="h-9 w-4/5 rounded-lg motion-reduce:animate-none" />
      </div>

      <!-- 统一紧凑列表：子任务 + 依赖关联 -->
      <div v-else class="space-y-0.5">
        <button
          v-for="child in task.children"
          :key="child.id"
          type="button"
          class="flex w-full items-center gap-2.5 rounded-md px-2.5 py-2 text-left text-sm hover:bg-muted/60 dark:hover:bg-elevated/60 transition-colors"
          @click="emit('navigateTask', getTaskRouteKey(child))"
        >
          <span class="size-2 rounded-full shrink-0" :style="{ backgroundColor: child.stateColor }" />
          <span class="font-mono text-xs text-muted shrink-0 tabular-nums">{{ child.displayKey }}</span>
          <span class="flex-1 truncate text-default">{{ child.title }}</span>
          <span class="text-xs text-muted shrink-0">{{ child.stateName }}</span>
        </button>

        <div
          v-for="item in displayLinks"
          :key="item.key"
          class="group flex items-center justify-between gap-2.5 rounded-md px-2.5 py-2 text-sm hover:bg-muted/60 dark:hover:bg-elevated/60 transition-colors"
        >
          <div class="flex items-center gap-2 min-w-0">
            <span class="inline-flex items-center gap-1.5 rounded-md bg-elevated px-2 py-0.5 text-xs font-medium text-default shrink-0">
              <span class="size-1.5 rounded-full shrink-0" :style="{ backgroundColor: item.link.color || '#64748b' }" />
              {{ item.link.perspectiveLabel }}
            </span>
            <span class="text-xs text-muted shrink-0" aria-hidden="true">{{ item.arrow }}</span>
            <UIcon
              v-if="item.categoryMeta"
              :name="item.categoryMeta.icon"
              :title="item.categoryMeta.label"
              :aria-label="item.categoryMeta.label"
              class="size-3.5 shrink-0"
              :class="item.categoryTextClass"
            />
            <button
              type="button"
              class="font-mono text-xs text-primary hover:underline truncate text-left"
              :class="item.link.counterpartCategory === 'Closed' ? 'opacity-70' : ''"
              @click="emit('navigateTask', item.counterpartRouteKey)"
            >
              {{ item.counterpartKey }}
              <span class="font-sans text-sm text-default"> · {{ item.counterpartTitle }}</span>
            </button>
          </div>

          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-unlink"
            class="opacity-70 sm:opacity-0 sm:group-hover:opacity-100 transition-opacity"
            :disabled="onlineRestricted"
            :title="onlineRestricted ? '需联网操作' : '移除关联'"
            aria-label="移除关联"
            @click="emit('removeLink', task.id, item.counterpartTaskId, { linkTypeKey: item.link.linkTypeKey, direction: item.link.direction })"
          />
        </div>
      </div>

      <!-- 按需展开的新增子任务行 -->
      <form v-if="showAddChildForm" class="flex items-center gap-2 pt-1" @submit.prevent="emit('submitChild')">
        <UInput
          :model-value="childTitleDraft"
          size="sm"
          autofocus
          placeholder="输入子任务标题，回车拆解..."
          class="flex-1"
          :ui="{ base: 'text-base sm:text-sm' }"
          @update:model-value="(val: string) => emit('update:childTitleDraft', val)"
        />
        <UButton
          type="submit"
          size="sm"
          color="primary"
          variant="soft"
          label="添加"
          class="shrink-0"
          :disabled="!childTitleDraft.trim()"
        />
        <UButton
          size="sm"
          color="neutral"
          variant="ghost"
          label="取消"
          class="shrink-0"
          @click="emit('update:showAddChildForm', false)"
        />
      </form>

      <!-- 按需展开的建立关联行 -->
      <form v-if="showAddLinkForm" class="flex flex-col sm:flex-row sm:flex-wrap sm:items-center gap-2 pt-1" @submit.prevent="emit('submitLink')">
        <USelect
          :model-value="linkOptionValue"
          :items="linkOptionItems"
          size="sm"
          class="w-full sm:w-44"
          :disabled="onlineRestricted"
          aria-label="关联关系与方向"
          @update:model-value="(val: string) => emit('update:linkOptionValue', val)"
        />
        <USelect
          :model-value="linkTargetKey"
          :items="linkableTaskItems"
          placeholder="选择目标任务"
          size="sm"
          class="w-full sm:flex-1 sm:min-w-48"
          :disabled="onlineRestricted"
          @update:model-value="(val: string) => emit('update:linkTargetKey', val)"
        />
        <div class="flex items-center gap-1.5">
          <UButton
            type="submit"
            size="sm"
            color="primary"
            variant="soft"
            :label="onlineRestricted ? '需联网操作' : '建立关联'"
            :loading="linkSubmitting"
            :disabled="onlineRestricted || !linkTargetKey"
          />
          <UButton
            size="sm"
            color="neutral"
            variant="ghost"
            label="取消"
            @click="emit('update:showAddLinkForm', false)"
          />
        </div>
      </form>
    </div>
  </div>
</template>
