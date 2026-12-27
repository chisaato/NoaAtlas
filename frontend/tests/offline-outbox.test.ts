import { describe, expect, it } from 'vitest'
import {
  applyForceOverwrite,
  hasUnresolvedLocalReference,
  isLocalTaskId,
  rewriteOutboxReferences,
  sortOutboxFifo,
  type OutboxItem
} from '../app/utils/offlineOutbox'

describe('offlineOutbox engine', () => {
  it('recognizes local temp task ids', () => {
    expect(isLocalTaskId('local-abc-123')).toBe(true)
    expect(isLocalTaskId('ATLAS-1')).toBe(false)
    expect(isLocalTaskId(null)).toBe(false)
  })

  it('rewrites downstream outbox references after temp task creation succeeds', () => {
    const queue: OutboxItem[] = [
      {
        id: '1',
        kind: 'updateTask',
        status: 'pending',
        label: '修改标题',
        payload: { taskId: 'local-t1', title: '新标题', expectedUpdatedAt: '2026-12-27T00:00:00Z' },
        attempts: 0,
        createdAt: 100,
        updatedAt: 100
      },
      {
        id: '2',
        kind: 'addComment',
        status: 'pending',
        label: '评论',
        payload: { taskId: 'local-t1', contentMd: '补充说明' },
        attempts: 0,
        createdAt: 200,
        updatedAt: 200
      },
      {
        id: '3',
        kind: 'addSubtask',
        status: 'pending',
        label: '子任务',
        payload: { tempId: 'local-sub1', parentTaskId: 'local-t1', projectId: 'p1', title: '子项' },
        attempts: 0,
        createdAt: 300,
        updatedAt: 300
      }
    ]

    const rewritten = rewriteOutboxReferences(queue, 'local-t1', 'real-uuid-1')
    expect((rewritten[0]!.payload as { taskId: string }).taskId).toBe('real-uuid-1')
    expect((rewritten[1]!.payload as { taskId: string }).taskId).toBe('real-uuid-1')
    expect((rewritten[2]!.payload as { parentTaskId: string }).parentTaskId).toBe('real-uuid-1')
  })

  it('orders items FIFO by createdAt and clears expectedUpdatedAt on force overwrite', () => {
    const items: OutboxItem[] = [
      {
        id: 'b',
        kind: 'updateTask',
        status: 'conflict',
        label: '冲突项',
        payload: {
          taskId: 't1',
          title: '本地标题',
          expectedUpdatedAt: '2026-12-27T00:00:00Z'
        },
        attempts: 1,
        createdAt: 200,
        updatedAt: 200
      },
      {
        id: 'a',
        kind: 'addComment',
        status: 'pending',
        label: '先入队',
        payload: { taskId: 't1', contentMd: 'hello' },
        attempts: 0,
        createdAt: 100,
        updatedAt: 100
      }
    ]

    const ordered = sortOutboxFifo(items)
    expect(ordered.map(i => i.id)).toEqual(['a', 'b'])

    const forced = applyForceOverwrite(items[0]!)
    expect(forced.status).toBe('pending')
    expect(forced.conflict).toBeUndefined()
    expect(forced.kind === 'updateTask' ? forced.payload.expectedUpdatedAt : 'unexpected').toBeUndefined()
  })

  it('detects unresolved local tempId references to block dependent outbox items', () => {
    const commentOnLocal: OutboxItem = {
      id: 'c1',
      kind: 'addComment',
      status: 'pending',
      label: 'comment',
      payload: { taskId: 'local-abc', contentMd: 'hi' },
      attempts: 0,
      createdAt: 1,
      updatedAt: 1
    }
    expect(hasUnresolvedLocalReference(commentOnLocal)).toBe(true)
    expect(hasUnresolvedLocalReference(commentOnLocal, id => id === 'local-abc' ? 'real-1' : id)).toBe(false)
  })
})
