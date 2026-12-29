import { describe, expect, it } from 'vitest'
import {
  computeShiftRangeIds,
  runWithConcurrency,
  useTaskBulkSelection
} from '../app/composables/useTaskBulkSelection'
import type { TaskItem } from '../app/types/atlas'

function makeTask(id: string): TaskItem {
  return {
    id,
    projectId: 'p1',
    projectName: 'Proj',
    stateId: 's1',
    stateName: '待办',
    stateCategory: 'Open',
    stateColor: '#3b82f6',
    number: 1,
    seqNum: 1,
    displayKey: id,
    title: `Task ${id}`,
    priority: 'Medium',
    sortOrder: 0,
    childTotal: 0,
    childClosed: 0,
    unresolvedBlockerCount: 0,
    isReady: true,
    labels: [],
    createdAt: '2026-12-30T00:00:00Z',
    updatedAt: '2026-12-30T00:00:00Z'
  }
}

describe('computeShiftRangeIds', () => {
  const ordered = ['t1', 't2', 't3', 't4', 't5']

  it('selects forward and backward inclusive ranges', () => {
    expect(computeShiftRangeIds(ordered, 't2', 't4')).toEqual(['t2', 't3', 't4'])
    expect(computeShiftRangeIds(ordered, 't4', 't2')).toEqual(['t2', 't3', 't4'])
    expect(computeShiftRangeIds(ordered, 't3', 't3')).toEqual(['t3'])
  })

  it('falls back to target when anchor is missing', () => {
    expect(computeShiftRangeIds(ordered, null, 't3')).toEqual(['t3'])
    expect(computeShiftRangeIds(ordered, 'missing', 't3')).toEqual(['t3'])
  })
})

describe('useTaskBulkSelection', () => {
  it('supports toggle, shift-range, select-all, prune, and ignores local tasks', () => {
    const tasks = [makeTask('t1'), makeTask('local-1'), makeTask('t2'), makeTask('t3')]
    const sel = useTaskBulkSelection()

    sel.toggleSelect(tasks[1]!, tasks, false)
    expect(sel.selectedIds.value.size).toBe(0)

    sel.toggleSelect(tasks[0]!, tasks, false)
    expect([...sel.selectedIds.value]).toEqual(['t1'])

    sel.toggleSelect(tasks[3]!, tasks, true)
    expect([...sel.selectedIds.value]).toEqual(['t1', 't2', 't3'])

    sel.toggleSelectAll(tasks)
    expect(sel.selectedIds.value.size).toBe(0)

    sel.toggleSelectAll(tasks)
    expect([...sel.selectedIds.value]).toEqual(['t1', 't2', 't3'])

    sel.pruneToTasks([tasks[0]!, tasks[2]!])
    expect([...sel.selectedIds.value]).toEqual(['t1', 't2'])

    sel.clear()
    expect(sel.selectedIds.value.size).toBe(0)
    expect(sel.selectionMode.value).toBe(false)
  })

  it('manages selectionMode lifecycle with enterSelectionMode, exitSelectionMode, and clear', () => {
    const tasks = [makeTask('t1'), makeTask('local-1'), makeTask('t2')]
    const sel = useTaskBulkSelection()

    expect(sel.selectionMode.value).toBe(false)

    sel.enterSelectionMode()
    expect(sel.selectionMode.value).toBe(true)
    expect(sel.selectedIds.value.size).toBe(0)

    sel.enterSelectionMode(tasks[1])
    expect(sel.selectionMode.value).toBe(true)
    expect(sel.selectedIds.value.size).toBe(0)

    sel.enterSelectionMode(tasks[0])
    expect([...sel.selectedIds.value]).toEqual(['t1'])
    expect(sel.lastClickedId.value).toBe('t1')

    sel.enterSelectionMode(tasks[0])
    expect([...sel.selectedIds.value]).toEqual(['t1'])

    sel.exitSelectionMode()
    expect(sel.selectionMode.value).toBe(false)
    expect(sel.selectedIds.value.size).toBe(0)
    expect(sel.lastClickedId.value).toBeNull()

    sel.enterSelectionMode(tasks[2])
    expect(sel.selectionMode.value).toBe(true)
    sel.clear()
    expect(sel.selectionMode.value).toBe(false)
    expect(sel.selectedIds.value.size).toBe(0)
  })
})

describe('runWithConcurrency', () => {
  it('limits concurrency, tracks progress, and preserves partial failures', async () => {
    let active = 0
    let maxActive = 0
    const progressCalls: Array<[number, number]> = []

    const results = await runWithConcurrency(
      [1, 2, 3, 4, 5, 6],
      2,
      async (n) => {
        active += 1
        maxActive = Math.max(maxActive, active)
        await new Promise(resolve => setTimeout(resolve, 5))
        active -= 1
        if (n === 4) throw new Error('boom')
        return n * 10
      },
      (done, total) => progressCalls.push([done, total])
    )

    expect(maxActive).toBeLessThanOrEqual(2)
    expect(progressCalls.length).toBe(6)
    expect(progressCalls[5]).toEqual([6, 6])
    expect(results.filter(r => r.ok).length).toBe(5)
    expect(results[3]?.ok).toBe(false)
  })
})
