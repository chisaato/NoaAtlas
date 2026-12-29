import type { StateCategory, TaskItem, TaskPriority } from '~/types/atlas'
import { runWithConcurrency, useTaskBulkSelection } from '~/composables/useTaskBulkSelection'

export interface UseWorkspaceBulkActionsOptions {
  api: ReturnType<typeof useAtlasApi>
  toast: ReturnType<typeof useToast>
  visibleTasks: Ref<TaskItem[]>
  isOnline: Ref<boolean>
  refreshAll: () => Promise<void>
  refreshMetadata: (opts?: { force?: boolean }) => Promise<void>
}

export function useWorkspaceBulkActions(options: UseWorkspaceBulkActionsOptions) {
  const selection = useTaskBulkSelection()
  const busy = ref(false)
  const progress = ref<{ done: number; total: number } | null>(null)

  watch(options.visibleTasks, (tasks) => {
    selection.pruneToTasks(tasks)
  })

  const selectedTasks = computed(() =>
    options.visibleTasks.value.filter(t => selection.selectedIds.value.has(t.id))
  )

  function toggleSelect(task: TaskItem, shiftKey = false) {
    selection.toggleSelect(task, options.visibleTasks.value, shiftKey)
  }

  function toggleSelectAll(tasks?: readonly TaskItem[]) {
    selection.toggleSelectAll(tasks ?? options.visibleTasks.value)
  }

  async function runBatch(
    targets: readonly TaskItem[],
    actionLabel: string,
    refreshMeta: boolean,
    worker: (task: TaskItem) => Promise<unknown>
  ) {
    if (!options.isOnline.value) {
      options.toast.add({ title: '离线模式下暂不支持批量操作', color: 'warning' })
      return
    }
    if (busy.value || targets.length === 0) return

    busy.value = true
    progress.value = { done: 0, total: targets.length }

    try {
      const results = await runWithConcurrency(
        targets,
        4,
        worker,
        (done, total) => {
          progress.value = { done, total }
        }
      )

      const failedIds = new Set<string>()
      let succeeded = 0
      for (const r of results) {
        if (r.ok) {
          succeeded += 1
        } else {
          failedIds.add(r.item.id)
        }
      }

      if (refreshMeta) {
        await Promise.all([
          options.refreshMetadata({ force: true }),
          options.refreshAll()
        ])
      } else {
        await options.refreshAll()
      }

      if (failedIds.size === 0) {
        selection.clear()
        options.toast.add({
          title: `${actionLabel}完成（${succeeded} 项）`,
          color: 'success'
        })
      } else {
        selection.selectedIds.value = failedIds
        options.toast.add({
          title: `${actionLabel}部分完成：成功 ${succeeded} 项，失败 ${failedIds.size} 项`,
          description: '失败任务已保留选中状态，可重试。',
          color: 'warning'
        })
      }
    } finally {
      busy.value = false
      progress.value = null
    }
  }

  async function moveToProject(targetProjectId: string, targetProjectName?: string) {
    const targets = selectedTasks.value.filter(t => t.projectId !== targetProjectId)
    if (targets.length === 0) {
      options.toast.add({ title: '所选任务已全部在目标项目中', color: 'neutral' })
      return
    }
    const label = targetProjectName ? `迁移至「${targetProjectName}」` : '迁移项目'
    await runBatch(targets, label, true, task =>
      options.api.updateTask(task.id, { moveToProjectId: targetProjectId })
    )
  }

  async function setCategory(category: StateCategory) {
    const targets = selectedTasks.value
    const labelMap: Record<StateCategory, string> = {
      Open: '设为待办',
      Active: '设为进行中',
      Closed: '设为已结束'
    }
    await runBatch(targets, labelMap[category], false, task =>
      options.api.updateTask(task.id, { targetCategory: category })
    )
  }

  async function setPriority(priority: TaskPriority) {
    const targets = selectedTasks.value
    await runBatch(targets, '批量设置优先级', false, task =>
      options.api.updateTask(task.id, { priority })
    )
  }

  async function addLabels(labelIds: string[]) {
    if (labelIds.length === 0) return
    const targets = selectedTasks.value
    await runBatch(targets, '批量添加标签', false, task =>
      options.api.updateTask(task.id, { addLabelIds: labelIds })
    )
  }

  async function deleteSelected() {
    const targets = selectedTasks.value
    await runBatch(targets, '批量删除', true, task =>
      options.api.deleteTask(task.id)
    )
  }

  return {
    selectedIds: selection.selectedIds,
    selectionMode: selection.selectionMode,
    selectedTasks,
    busy,
    progress,
    enterSelectionMode: selection.enterSelectionMode,
    exitSelectionMode: selection.exitSelectionMode,
    toggleSelect,
    toggleSelectAll,
    clear: selection.clear,
    moveToProject,
    setCategory,
    setPriority,
    addLabels,
    deleteSelected
  }
}
