import { describe, expect, it } from 'vitest'
import type { TaskItem } from '../app/types/atlas'
import { buildWbsTreeRows, hasAnyWbsHierarchy } from '../app/utils/taskWbsTree'
import { groupTasksByAxis, TASK_GROUP_BY_ITEMS } from '../app/utils/taskGrouping'

function makeTask(overrides: Partial<TaskItem> & { id: string; title: string }): TaskItem {
  const num = Number(overrides.number ?? 1)
  const displayKey = overrides.displayKey ?? `WBS-${num}`
  return {
    id: overrides.id,
    number: num,
    displayKey,
    projectId: 'proj-1',
    projectName: 'WBS 项目',
    projectPrefix: 'WBS',
    isImplicitProject: false,
    namespaceProjectId: 'proj-1',
    seqNum: num,
    shortKey: displayKey,
    parentTaskId: null,
    parentKey: null,
    parentDisplayKey: null,
    parentTitle: null,
    stateId: 'st-open',
    stateName: '待处理',
    stateCategory: 'Open',
    stateColor: '#3b82f6',
    resolution: 'None',
    title: overrides.title,
    descriptionMd: null,
    emoji: null,
    priority: 'Medium',
    sortOrder: num,
    assigneePrincipalId: null,
    assigneeName: null,
    assigneeKind: null,
    creatorPrincipalId: 'user-1',
    childTotal: 0,
    childDone: 0,
    unresolvedBlockerCount: 0,
    isReady: true,
    cycleIds: [],
    mountedProjectIds: [],
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    closedAt: null,
    labels: [],
    metadata: null,
    ...overrides
  }
}

describe('taskWbsTree', () => {
  it('按多层嵌套构建 WBS 树并严格保持同级原始顺序', () => {
    const p1 = makeTask({ id: 'p1', number: 1, title: '主工作包 A', childTotal: 2 })
    const c2 = makeTask({ id: 'c2', number: 2, title: '子任务 A-2', parentTaskId: 'p1', childTotal: 1 })
    const c1 = makeTask({ id: 'c1', number: 3, title: '子任务 A-1', parentTaskId: 'p1' })
    const g1 = makeTask({ id: 'g1', number: 4, title: '孙任务 A-2-1', parentTaskId: 'c2' })
    const solo = makeTask({ id: 'solo', number: 5, title: '独立任务' })

    // 刻意保持 c2 在 c1 之前，验证同级顺序不被打乱
    const rows = buildWbsTreeRows([p1, c2, c1, g1, solo], new Set())

    expect(rows.map(r => [r.task.id, r.depth, r.hasLoadedChildren, r.isCollapsed, r.isOrphanChild])).toEqual([
      ['p1', 0, true, false, false],
      ['c2', 1, true, false, false],
      ['g1', 2, false, false, false],
      ['c1', 1, false, false, false],
      ['solo', 0, false, false, false]
    ])
    expect(hasAnyWbsHierarchy([p1, c2, c1, g1, solo])).toBe(true)
    expect(hasAnyWbsHierarchy([solo])).toBe(false)
  })

  it('折叠父节点时隐藏全部后代且不泄漏到顶层', () => {
    const p1 = makeTask({ id: 'p1', number: 1, title: '父任务' })
    const c1 = makeTask({ id: 'c1', number: 2, title: '子任务', parentTaskId: 'p1' })
    const g1 = makeTask({ id: 'g1', number: 3, title: '孙任务', parentTaskId: 'c1' })
    const p2 = makeTask({ id: 'p2', number: 4, title: '独立任务' })

    const rows = buildWbsTreeRows([p1, c1, g1, p2], new Set(['p1']))

    expect(rows.map(r => [r.task.id, r.depth, r.hasLoadedChildren, r.isCollapsed])).toEqual([
      ['p1', 0, true, true],
      ['p2', 0, false, false]
    ])
  })

  it('父任务不在当前列表时标记为孤儿子任务（depth=0, isOrphanChild=true）', () => {
    const orphan = makeTask({
      id: 'orphan-1',
      number: 10,
      title: '被筛选出的子任务',
      parentTaskId: 'missing-parent',
      parentDisplayKey: 'WBS-1',
      parentTitle: '隐藏的父工作包'
    })

    const rows = buildWbsTreeRows([orphan], new Set())

    expect(rows).toHaveLength(1)
    expect(rows[0]).toMatchObject({
      depth: 0,
      hasLoadedChildren: false,
      isCollapsed: false,
      isOrphanChild: true
    })
    expect(hasAnyWbsHierarchy([orphan])).toBe(true)
  })

  it('存在自环或互环时不会死循环且不丢失任何任务', () => {
    const a = makeTask({ id: 'a', number: 1, title: '节点 A', parentTaskId: 'b' })
    const b = makeTask({ id: 'b', number: 2, title: '节点 B', parentTaskId: 'a' })
    const selfLoop = makeTask({ id: 'self', number: 3, title: '自环节点', parentTaskId: 'self' })

    const rows = buildWbsTreeRows([a, b, selfLoop], new Set())

    expect(rows.map(r => r.task.id)).toEqual(['self', 'a', 'b'])
    expect(rows[0]!.isOrphanChild).toBe(false)
    expect(rows[1]!.depth).toBe(0)
    expect(rows[2]!.depth).toBe(1)
  })
})

describe('taskGrouping (wbs swimlanes)', () => {
  it('泳道选项首位为 WBS 工作包', () => {
    expect(TASK_GROUP_BY_ITEMS[0]).toEqual({ label: 'WBS 工作包', value: 'wbs' })
  })

  it('父工作包作泳道头不重复占格，子孙任务归入根工作包，独立任务归底', () => {
    const parent = makeTask({
      id: 'p1',
      number: 1,
      displayKey: 'WBS-1',
      title: '主工作包：看板升级',
      childTotal: 3,
      childDone: 1
    })
    const c1 = makeTask({
      id: 'c1',
      number: 2,
      title: '子任务 1',
      parentTaskId: 'p1',
      stateCategory: 'Closed'
    })
    const c2 = makeTask({
      id: 'c2',
      number: 3,
      title: '子任务 2',
      parentTaskId: 'p1',
      stateCategory: 'Active'
    })
    const g1 = makeTask({
      id: 'g1',
      number: 4,
      title: '孙任务 2-1',
      parentTaskId: 'c2',
      stateCategory: 'Open'
    })
    const standalone = makeTask({
      id: 's1',
      number: 5,
      title: '独立任务'
    })

    const buckets = groupTasksByAxis([standalone, parent, c1, c2, g1], 'wbs')

    expect(buckets).toHaveLength(2)
    expect(buckets[0]).toMatchObject({
      key: 'wbs:p1',
      label: '主工作包：看板升级',
      headerKey: 'WBS-1',
      progress: { done: 1, total: 3 }
    })
    expect(buckets[0]!.headerTask?.id).toBe('p1')
    // 父工作包不重复出现在列格内
    expect(buckets[0]!.tasks.map(t => t.id)).toEqual(['c1', 'c2', 'g1'])

    expect(buckets[1]).toMatchObject({
      key: 'standalone',
      label: '独立任务',
      isStandalone: true
    })
    expect(buckets[1]!.tasks.map(t => t.id)).toEqual(['s1'])
  })

  it('父任务被筛选隐藏时按 parentTaskId + parentDisplayKey/parentTitle 聚合，无独立任务时不渲染空桶', () => {
    const c1 = makeTask({
      id: 'c1',
      number: 11,
      title: '孤儿子任务 1',
      parentTaskId: 'ext-p1',
      parentDisplayKey: 'HIMARI-1',
      parentTitle: '跨页父工作包',
      stateCategory: 'Closed'
    })
    const c2 = makeTask({
      id: 'c2',
      number: 12,
      title: '孤儿子任务 2',
      parentTaskId: 'ext-p1',
      parentDisplayKey: 'HIMARI-1',
      parentTitle: '跨页父工作包',
      stateCategory: 'Active'
    })

    const buckets = groupTasksByAxis([c1, c2], 'wbs')

    expect(buckets).toHaveLength(1)
    expect(buckets[0]).toMatchObject({
      key: 'wbs-ext:ext-p1',
      headerKey: 'HIMARI-1',
      label: '跨页父工作包',
      progress: { done: 1, total: 2 }
    })
    expect(buckets[0]!.headerTask).toBeUndefined()
    expect(buckets[0]!.tasks.map(t => t.id)).toEqual(['c1', 'c2'])
  })
})
