import { describe, expect, it } from 'vitest'
import {
  DEFAULT_TASK_SORT,
  parseTaskSortPreference,
  sortTasks
} from '../app/utils/taskSorting'
import { groupTasksByAxis } from '../app/utils/taskGrouping'
import type { TaskItem } from '../app/types/atlas'

function makeTask(overrides: Partial<TaskItem> & { id: string; number: number }): TaskItem {
  return {
    displayKey: `ATLAS-${overrides.number}`,
    projectId: 'p1',
    projectName: 'NoaAtlas',
    projectPrefix: 'ATLAS',
    isImplicitProject: false,
    namespaceProjectId: 'p1',
    seqNum: overrides.number,
    shortKey: `ATLAS-${overrides.number}`,
    parentTaskId: null,
    parentKey: null,
    stateId: 's1',
    stateName: '待办',
    stateCategory: 'Open',
    stateColor: '#3b82f6',
    resolution: 'None',
    title: `Task ${overrides.number}`,
    descriptionMd: null,
    emoji: null,
    priority: 'Medium',
    sortOrder: overrides.number,
    assigneePrincipalId: null,
    assigneeName: null,
    assigneeKind: null,
    creatorPrincipalId: 'u1',
    childTotal: 0,
    childDone: 0,
    unresolvedBlockerCount: 0,
    isReady: true,
    cycleIds: [],
    mountedProjectIds: [],
    createdAt: '2026-12-01T00:00:00Z',
    updatedAt: '2026-12-01T00:00:00Z',
    closedAt: null,
    ...overrides
  }
}

describe('taskSorting', () => {
  const sample: TaskItem[] = [
    makeTask({
      id: '1',
      number: 1,
      priority: 'Low',
      stateCategory: 'Closed',
      createdAt: '2026-12-01T10:00:00Z',
      updatedAt: '2026-12-05T10:00:00Z'
    }),
    makeTask({
      id: '2',
      number: 2,
      priority: 'Urgent',
      stateCategory: 'Open',
      createdAt: '2026-12-03T10:00:00Z',
      updatedAt: '2026-12-03T10:00:00Z'
    }),
    makeTask({
      id: '3',
      number: 3,
      priority: 'High',
      stateCategory: 'Active',
      createdAt: '2026-12-02T10:00:00Z',
      updatedAt: '2026-12-06T10:00:00Z'
    })
  ]

  it('defaults to updatedAt descending and does not mutate input array', () => {
    expect(DEFAULT_TASK_SORT).toEqual({ field: 'updatedAt', dir: 'desc' })
    const sorted = sortTasks(sample, DEFAULT_TASK_SORT.field, DEFAULT_TASK_SORT.dir)
    expect(sorted.map(t => t.id)).toEqual(['3', '1', '2'])
    expect(sample.map(t => t.id)).toEqual(['1', '2', '3'])
  })

  it('sorts by createdAt, priority, number, and state in both directions', () => {
    expect(sortTasks(sample, 'createdAt', 'desc').map(t => t.id)).toEqual(['2', '3', '1'])
    expect(sortTasks(sample, 'createdAt', 'asc').map(t => t.id)).toEqual(['1', '3', '2'])

    expect(sortTasks(sample, 'priority', 'desc').map(t => t.id)).toEqual(['2', '3', '1'])
    expect(sortTasks(sample, 'priority', 'asc').map(t => t.id)).toEqual(['1', '3', '2'])

    expect(sortTasks(sample, 'number', 'desc').map(t => t.id)).toEqual(['3', '2', '1'])
    expect(sortTasks(sample, 'number', 'asc').map(t => t.id)).toEqual(['1', '2', '3'])

    expect(sortTasks(sample, 'state', 'desc').map(t => t.id)).toEqual(['3', '2', '1'])
    expect(sortTasks(sample, 'state', 'asc').map(t => t.id)).toEqual(['1', '2', '3'])
  })

  it('parses persisted sort preference safely', () => {
    expect(parseTaskSortPreference(null)).toEqual(DEFAULT_TASK_SORT)
    expect(parseTaskSortPreference('invalid-json')).toEqual(DEFAULT_TASK_SORT)
    expect(parseTaskSortPreference(JSON.stringify({ field: 'unknown', dir: 'sideways' }))).toEqual(DEFAULT_TASK_SORT)
    expect(parseTaskSortPreference(JSON.stringify({ field: 'priority', dir: 'asc' }))).toEqual({ field: 'priority', dir: 'asc' })
  })
})

describe('groupTasksByAxis', () => {
  const tasks: TaskItem[] = [
    makeTask({ id: '1', number: 1, stateCategory: 'Open', projectId: 'p1', projectPrefix: 'ATLAS', projectName: 'NoaAtlas', assigneePrincipalId: 'u1', assigneeName: 'Noa', priority: 'Urgent' }),
    makeTask({ id: '2', number: 2, stateCategory: 'Active', projectId: 'p2', projectPrefix: null, projectName: 'Inbox', assigneePrincipalId: null, assigneeName: null, priority: 'Low' }),
    makeTask({ id: '3', number: 3, stateCategory: 'Open', projectId: 'p1', projectPrefix: 'ATLAS', projectName: 'NoaAtlas', assigneePrincipalId: 'u1', assigneeName: 'Noa', priority: 'Urgent' })
  ]

  it('returns single bucket for none axis using custom emptyLabel', () => {
    expect(groupTasksByAxis(tasks, 'none', '全部')).toEqual([{ key: 'all', label: '全部', tasks }])
  })

  it('groups by category, project, assignee, and priority consistently', () => {
    const byCat = groupTasksByAxis(tasks, 'category')
    expect(byCat.map(g => [g.key, g.label, g.tasks.length])).toEqual([
      ['Open', '待处理', 2],
      ['Active', '进行中', 1]
    ])

    const byProject = groupTasksByAxis(tasks, 'project')
    expect(byProject.map(g => [g.key, g.label, g.tasks.length])).toEqual([
      ['p1', 'ATLAS · NoaAtlas', 2],
      ['p2', 'Inbox', 1]
    ])

    const byAssignee = groupTasksByAxis(tasks, 'assignee')
    expect(byAssignee.map(g => [g.key, g.label, g.tasks.length])).toEqual([
      ['u1', 'Noa', 2],
      ['unassigned', '未认领', 1]
    ])

    const byPriority = groupTasksByAxis(tasks, 'priority')
    expect(byPriority.map(g => [g.key, g.label, g.tasks.length])).toEqual([
      ['Urgent', '紧急', 2],
      ['Low', '低', 1]
    ])
  })
})
