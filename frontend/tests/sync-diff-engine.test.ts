import { describe, expect, it, vi } from 'vitest'
import type { TaskDetail } from '../app/types/atlas'
import type { OutboxItem } from '../app/utils/offlineOutbox'
import type { ComposerDraftSummary, TaskDetailDraftSummary } from '../app/utils/localStorageInspector'
import { computeSyncDiff, mapWithConcurrency } from '../app/utils/syncDiffEngine'

function makeTaskDetail(overrides: Partial<TaskDetail> = {}): TaskDetail {
  return {
    id: 'task-1',
    number: 1,
    displayKey: 'NOA-1',
    projectId: 'proj-1',
    projectName: '核心项目',
    projectPrefix: 'NOA',
    isImplicitProject: false,
    namespaceProjectId: 'proj-1',
    seqNum: 1,
    shortKey: 'NOA-1',
    aliases: ['NOA-1'],
    parentTaskId: null,
    parentKey: null,
    parentTitle: null,
    stateId: 'state-open',
    stateName: '待办',
    stateCategory: 'Open',
    stateColor: '#64748b',
    resolution: 'None',
    title: '云端标题',
    descriptionMd: '云端正文',
    emoji: null,
    priority: 'Medium',
    sortOrder: 0,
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
    labels: [],
    children: [],
    links: [],
    activities: [],
    activitiesHasMore: false,
    activitiesNextCursor: null,
    createdAt: '2026-01-01T00:00:00Z',
    updatedAt: '2026-01-01T00:00:00Z',
    closedAt: null,
    ...overrides
  }
}

describe('syncDiffEngine', () => {
  it('并发限流上限严格 <= 4 且对同一 taskId 去重', async () => {
    let active = 0
    let maxActive = 0

    const items = Array.from({ length: 10 }, (_, idx) => `id-${idx}`)
    await mapWithConcurrency(items, 10, async (item) => {
      active += 1
      maxActive = Math.max(maxActive, active)
      await new Promise(resolve => setTimeout(resolve, 10))
      active -= 1
      return item
    })

    expect(maxActive).toBeLessThanOrEqual(4)
    expect(maxActive).toBeGreaterThan(1)

    let diffActive = 0
    let diffMaxActive = 0
    const fetchedIds: string[] = []

    const outbox: OutboxItem[] = Array.from({ length: 6 }, (_, i) => ({
      id: `ob-${i}`,
      kind: 'updateTask',
      status: 'pending',
      label: `更新 ${i}`,
      payload: {
        taskId: `task-${i % 5}`,
        title: `新标题 ${i}`
      },
      attempts: 0,
      createdAt: 1000 + i,
      updatedAt: 1000 + i
    }))

    await computeSyncDiff({
      outbox,
      taskDrafts: [
        {
          taskId: 'task-0',
          workspaceId: 'ws-1',
          dirtyFields: ['title'],
          title: '草稿标题',
          updatedAt: 2000,
          source: 'idb'
        }
      ],
      composerDraft: null,
      concurrency: 99,
      fetchTask: async (taskId) => {
        fetchedIds.push(taskId)
        diffActive += 1
        diffMaxActive = Math.max(diffMaxActive, diffActive)
        await new Promise(resolve => setTimeout(resolve, 10))
        diffActive -= 1
        return makeTaskDetail({ id: taskId, displayKey: `NOA-${taskId}` })
      }
    })

    expect(diffMaxActive).toBeLessThanOrEqual(4)
    expect(new Set(fetchedIds).size).toBe(5)
    expect(fetchedIds).toHaveLength(5)
  })

  it('跳过对 local-* 临时 ID 与未解除依赖项的远端请求', async () => {
    const fetchTask = vi.fn(async (id: string) => makeTaskDetail({ id }))

    const outbox: OutboxItem[] = [
      {
        id: 'ob-create',
        kind: 'createTask',
        status: 'pending',
        label: '新建离线任务',
        payload: {
          tempId: 'local-temp-1',
          title: '离线任务',
          descriptionMd: '离线正文'
        },
        attempts: 0,
        createdAt: 100,
        updatedAt: 100
      },
      {
        id: 'ob-update-dep',
        kind: 'updateTask',
        status: 'pending',
        label: '更新离线任务',
        payload: {
          taskId: 'local-temp-1',
          title: '修改后标题'
        },
        attempts: 0,
        createdAt: 200,
        updatedAt: 200
      },
      {
        id: 'ob-comment-dep',
        kind: 'addComment',
        status: 'pending',
        label: '评论离线任务',
        payload: {
          taskId: 'local-temp-1',
          contentMd: '一条评论'
        },
        attempts: 0,
        createdAt: 300,
        updatedAt: 300
      },
      {
        id: 'ob-subtask-dep',
        kind: 'addSubtask',
        status: 'pending',
        label: '子任务',
        payload: {
          tempId: 'local-temp-2',
          parentTaskId: 'local-temp-1',
          projectId: 'proj-1',
          title: '子任务标题'
        },
        attempts: 0,
        createdAt: 400,
        updatedAt: 400
      }
    ]

    const taskDrafts: TaskDetailDraftSummary[] = [
      {
        taskId: 'local-temp-1',
        workspaceId: 'ws-1',
        dirtyFields: ['description'],
        descriptionMd: '临时草稿',
        updatedAt: 500,
        source: 'idb'
      }
    ]

    const composerDraft: ComposerDraftSummary = {
      workspaceId: 'ws-1',
      title: '新建草稿',
      descriptionPreview: '草稿内容',
      projectId: 'proj-1',
      updatedAt: 600,
      source: 'localStorage'
    }

    const items = await computeSyncDiff({
      outbox,
      taskDrafts,
      composerDraft,
      fetchTask
    })

    expect(fetchTask).not.toHaveBeenCalled()
    expect(items.find(i => i.rawId === 'ob-create')?.status).toBe('safe_push')
    expect(items.find(i => i.rawId === 'ob-create')?.defaultDecision).toBe('push')
    expect(items.find(i => i.rawId === 'ob-update-dep')?.status).toBe('depends_on_local')
    expect(items.find(i => i.rawId === 'ob-update-dep')?.defaultDecision).toBe('skip')
    expect(items.find(i => i.rawId === 'ob-comment-dep')?.status).toBe('depends_on_local')
    expect(items.find(i => i.rawId === 'ob-subtask-dep')?.status).toBe('depends_on_local')
    expect(items.find(i => i.id === 'draft:task:local-temp-1')?.status).toBe('depends_on_local')
    expect(items.find(i => i.id === 'draft:task:local-temp-1')?.defaultDecision).toBe('keep')
    expect(items.find(i => i.id === 'draft:composer')?.status).toBe('local_draft_only')
    expect(items.find(i => i.id === 'draft:composer')?.defaultDecision).toBe('keep')
  })

  it('正确识别 7 类状态、字段级 diff 与默认安全策略', async () => {
    const outbox: OutboxItem[] = [
      {
        id: 'ob-safe',
        kind: 'updateTask',
        status: 'pending',
        label: '安全更新',
        payload: {
          taskId: 't-safe',
          title: '本地新标题',
          priority: 'High',
          expectedUpdatedAt: '2026-01-01T00:00:00Z'
        },
        attempts: 0,
        createdAt: 100,
        updatedAt: 100
      },
      {
        id: 'ob-conflict',
        kind: 'updateTask',
        status: 'pending',
        label: '冲突更新',
        payload: {
          taskId: 't-conflict',
          title: '本地标题',
          descriptionMd: '本地正文',
          expectedUpdatedAt: '2026-01-01T00:00:00Z',
          baseTitle: '旧基线标题'
        },
        attempts: 0,
        createdAt: 200,
        updatedAt: 200
      },
      {
        id: 'ob-404',
        kind: 'updateTask',
        status: 'pending',
        label: '缺失更新',
        payload: { taskId: 't-404', title: 'X' },
        attempts: 0,
        createdAt: 300,
        updatedAt: 300
      },
      {
        id: 'ob-403',
        kind: 'addComment',
        status: 'pending',
        label: '无权限评论',
        payload: { taskId: 't-403', contentMd: '评论' },
        attempts: 0,
        createdAt: 350,
        updatedAt: 350
      },
      {
        id: 'ob-synced',
        kind: 'updateTask',
        status: 'pending',
        label: '已一致更新',
        payload: {
          taskId: 't-synced',
          title: '云端标题',
          descriptionMd: '云端正文'
        },
        attempts: 0,
        createdAt: 400,
        updatedAt: 400
      },
      {
        id: 'ob-500',
        kind: 'updateTask',
        status: 'pending',
        label: '网络异常更新',
        payload: { taskId: 't-500', title: 'Y' },
        attempts: 0,
        createdAt: 500,
        updatedAt: 500
      }
    ]

    const taskDrafts: TaskDetailDraftSummary[] = [
      {
        taskId: 't-safe',
        workspaceId: 'ws-1',
        dirtyFields: ['description', 'comment', 'childTitle'],
        descriptionMd: '草稿正文',
        comment: '草稿评论',
        childTitle: '草稿子任务',
        updatedAt: 700,
        source: 'idb'
      },
      {
        taskId: 't-synced',
        workspaceId: 'ws-1',
        dirtyFields: ['title'],
        title: '云端标题',
        updatedAt: 800,
        source: 'localStorage'
      },
      {
        taskId: 't-404',
        workspaceId: 'ws-1',
        dirtyFields: ['title'],
        title: '缺失任务的草稿',
        updatedAt: 900,
        source: 'idb'
      }
    ]

    const items = await computeSyncDiff({
      outbox,
      taskDrafts,
      composerDraft: null,
      fetchTask: async (id) => {
        if (id === 't-404') throw Object.assign(new Error('Not Found'), { status: 404 })
        if (id === 't-403') throw Object.assign(new Error('Forbidden'), { status: 403 })
        if (id === 't-500') throw Object.assign(new Error('Internal Server Error'), { status: 500 })
        if (id === 't-conflict') {
          return makeTaskDetail({
            id: 't-conflict',
            title: '云端已改标题',
            descriptionMd: '云端已改正文',
            updatedAt: '2026-01-02T00:00:00Z'
          })
        }
        return makeTaskDetail({ id })
      }
    })

    const safeOb = items.find(i => i.rawId === 'ob-safe')!
    expect(safeOb.status).toBe('safe_push')
    expect(safeOb.defaultDecision).toBe('push')
    expect(safeOb.fields.map(f => f.field)).toEqual(['title', 'priority'])
    expect(safeOb.fields[0]?.localValue).toBe('本地新标题')
    expect(safeOb.fields[0]?.remoteValue).toBe('云端标题')
    expect(safeOb.fields[0]?.changed).toBe(true)

    const conflictOb = items.find(i => i.rawId === 'ob-conflict')!
    expect(conflictOb.status).toBe('conflict')
    // 冲突项绝不默认覆盖，必须为 unresolved
    expect(conflictOb.defaultDecision).toBe('unresolved')
    expect(conflictOb.fields.some(f => f.field === 'title' && f.changed)).toBe(true)
    expect(conflictOb.fields.some(f => f.field === 'descriptionMd' && f.changed)).toBe(true)

    const missing404 = items.find(i => i.rawId === 'ob-404')!
    expect(missing404.status).toBe('remote_missing')
    expect(missing404.defaultDecision).toBe('use_server')

    const missing403 = items.find(i => i.rawId === 'ob-403')!
    expect(missing403.status).toBe('remote_missing')
    expect(missing403.defaultDecision).toBe('discard')

    const syncedOb = items.find(i => i.rawId === 'ob-synced')!
    expect(syncedOb.status).toBe('already_synced')
    expect(syncedOb.defaultDecision).toBe('use_server')

    const err500 = items.find(i => i.rawId === 'ob-500')!
    expect(err500.status).toBe('fetch_error')
    expect(err500.defaultDecision).toBe('skip')

    const safeDraft = items.find(i => i.id === 'draft:task:t-safe')!
    expect(safeDraft.status).toBe('safe_push')
    // 详情草稿绝不擅自提交，默认 keep
    expect(safeDraft.defaultDecision).toBe('keep')
    expect(safeDraft.fields.map(f => f.field)).toEqual(['descriptionMd', 'comment', 'childTitle'])

    const syncedDraft = items.find(i => i.id === 'draft:task:t-synced')!
    expect(syncedDraft.status).toBe('already_synced')
    expect(syncedDraft.defaultDecision).toBe('discard')

    const missingDraft = items.find(i => i.id === 'draft:task:t-404')!
    expect(missingDraft.status).toBe('remote_missing')
    expect(missingDraft.defaultDecision).toBe('discard')
  })
})
