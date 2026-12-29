import { ref } from 'vue'
import type { TaskItem } from '~/types/atlas'

export type ConcurrencyResult<T, R> =
  | { item: T; ok: true; value: R }
  | { item: T; ok: false; error: unknown }

export function isSelectableTask(task: Pick<TaskItem, 'id'>): boolean {
  return !task.id.startsWith('local-')
}

export function computeShiftRangeIds(
  orderedIds: readonly string[],
  anchorId: string | null,
  targetId: string
): string[] {
  if (!anchorId) return [targetId]
  const anchorIdx = orderedIds.indexOf(anchorId)
  const targetIdx = orderedIds.indexOf(targetId)
  if (anchorIdx === -1 || targetIdx === -1) {
    return [targetId]
  }
  const start = Math.min(anchorIdx, targetIdx)
  const end = Math.max(anchorIdx, targetIdx)
  return orderedIds.slice(start, end + 1)
}

export async function runWithConcurrency<T, R>(
  items: readonly T[],
  concurrency: number,
  worker: (item: T) => Promise<R>,
  onProgress?: (done: number, total: number) => void
): Promise<Array<ConcurrencyResult<T, R>>> {
  const total = items.length
  if (total === 0) return []

  const limit = Math.max(1, Math.min(concurrency, total))
  const results = new Array<ConcurrencyResult<T, R>>(total)
  let nextIndex = 0
  let done = 0

  async function runWorker() {
    while (true) {
      const idx = nextIndex++
      if (idx >= total) break
      const item = items[idx]!
      try {
        const value = await worker(item)
        results[idx] = { item, ok: true, value }
      } catch (error) {
        results[idx] = { item, ok: false, error }
      }
      done += 1
      onProgress?.(done, total)
    }
  }

  await Promise.all(Array.from({ length: limit }, () => runWorker()))
  return results
}

export function useTaskBulkSelection() {
  const selectedIds = ref<Set<string>>(new Set())
  const lastClickedId = ref<string | null>(null)
  const selectionMode = ref(false)

  function enterSelectionMode(initialTask?: TaskItem) {
    selectionMode.value = true
    if (initialTask && isSelectableTask(initialTask)) {
      if (!selectedIds.value.has(initialTask.id)) {
        const next = new Set(selectedIds.value)
        next.add(initialTask.id)
        selectedIds.value = next
      }
      lastClickedId.value = initialTask.id
    }
  }

  function toggleSelect(task: TaskItem, orderedTasks: readonly TaskItem[], shiftKey = false) {
    if (!isSelectableTask(task)) return

    const next = new Set(selectedIds.value)
    if (shiftKey && lastClickedId.value) {
      const selectableIds = orderedTasks.filter(isSelectableTask).map(t => t.id)
      const range = computeShiftRangeIds(selectableIds, lastClickedId.value, task.id)
      for (const id of range) {
        next.add(id)
      }
    } else if (next.has(task.id)) {
      next.delete(task.id)
    } else {
      next.add(task.id)
    }

    selectedIds.value = next
    lastClickedId.value = task.id
  }

  function toggleSelectAll(orderedTasks: readonly TaskItem[]) {
    const selectableIds = orderedTasks.filter(isSelectableTask).map(t => t.id)
    if (selectableIds.length === 0) return

    const next = new Set(selectedIds.value)
    const allSelected = selectableIds.every(id => next.has(id))
    if (allSelected) {
      for (const id of selectableIds) {
        next.delete(id)
      }
    } else {
      for (const id of selectableIds) {
        next.add(id)
      }
    }
    selectedIds.value = next
  }

  function pruneToTasks(visibleTasks: readonly TaskItem[]) {
    if (selectedIds.value.size === 0) return
    const visibleSet = new Set(visibleTasks.filter(isSelectableTask).map(t => t.id))
    let changed = false
    const next = new Set<string>()
    for (const id of selectedIds.value) {
      if (visibleSet.has(id)) {
        next.add(id)
      } else {
        changed = true
      }
    }
    if (changed) {
      selectedIds.value = next
    }
    if (lastClickedId.value && !visibleSet.has(lastClickedId.value)) {
      lastClickedId.value = null
    }
  }

  function clear() {
    if (selectedIds.value.size > 0) {
      selectedIds.value = new Set()
    }
    lastClickedId.value = null
    selectionMode.value = false
  }

  function exitSelectionMode() {
    clear()
  }

  return {
    selectedIds,
    lastClickedId,
    selectionMode,
    enterSelectionMode,
    exitSelectionMode,
    toggleSelect,
    toggleSelectAll,
    pruneToTasks,
    clear
  }
}
