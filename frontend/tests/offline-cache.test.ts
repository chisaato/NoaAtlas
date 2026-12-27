import { beforeEach, describe, expect, it } from 'vitest'
import {
  buildScopedKey,
  clearAllOfflineData,
  createMemoryOfflineAdapter,
  listOfflineRecordsByNamespace,
  pruneTaskDetailsLru,
  readOfflineRecord,
  setOfflineDbAdapter,
  TASK_DETAIL_TTL_MS,
  writeOfflineRecord
} from '../app/utils/offlineDb'
import {
  buildTaskDetailFromEntity,
  clearAtlasMemoryCache,
  shouldRevalidateCacheKey
} from '../app/composables/useAtlasCache'
import type { TaskItem } from '../app/types/atlas'

describe('offlineDb & SWR cache helpers', () => {
  beforeEach(async () => {
    setOfflineDbAdapter(createMemoryOfflineAdapter())
    clearAtlasMemoryCache()
    await clearAllOfflineData()
  })

  it('isolates cached records by userId and workspaceId namespaces', async () => {
    await writeOfflineRecord('taskEntities', 'u1', 'ws-a', 't1', { title: 'A1' }, 100)
    await writeOfflineRecord('taskEntities', 'u1', 'ws-b', 't1', { title: 'B1' }, 100)
    await writeOfflineRecord('taskEntities', 'u2', 'ws-a', 't1', { title: 'U2-A1' }, 100)

    expect(buildScopedKey('u1', 'ws-a', 't1')).toBe('u1:ws-a:t1')
    expect((await readOfflineRecord<{ title: string }>('taskEntities', 'u1', 'ws-a', 't1'))?.value.title).toBe('A1')
    expect((await readOfflineRecord<{ title: string }>('taskEntities', 'u1', 'ws-b', 't1'))?.value.title).toBe('B1')
    expect((await readOfflineRecord<{ title: string }>('taskEntities', 'u2', 'ws-a', 't1'))?.value.title).toBe('U2-A1')
    expect(await listOfflineRecordsByNamespace('taskEntities', 'u1', 'ws-a')).toHaveLength(1)
  })

  it('prunes taskDetails by LRU max entries and 14-day TTL', async () => {
    const now = 1_000_000_000_000
    await writeOfflineRecord('taskDetails', 'u1', 'ws-1', 'expired', { id: 'expired' }, now - TASK_DETAIL_TTL_MS - 1000)
    await writeOfflineRecord('taskDetails', 'u1', 'ws-1', 'old', { id: 'old' }, now - 5000)
    await writeOfflineRecord('taskDetails', 'u1', 'ws-1', 'mid', { id: 'mid' }, now - 3000)
    await writeOfflineRecord('taskDetails', 'u1', 'ws-1', 'new', { id: 'new' }, now - 1000)

    const removed = await pruneTaskDetailsLru('u1', 'ws-1', { maxEntries: 2, ttlMs: TASK_DETAIL_TTL_MS, now })
    expect(removed).toBe(2)

    const remaining = await listOfflineRecordsByNamespace<{ id: string }>('taskDetails', 'u1', 'ws-1')
    expect(remaining.map(r => r.value.id).sort()).toEqual(['mid', 'new'])
  })

  it('deduplicates revalidation within throttle window', () => {
    expect(shouldRevalidateCacheKey('list:p1', 3000, 1000)).toBe(true)
    expect(shouldRevalidateCacheKey('list:p1', 3000, 2500)).toBe(false)
    expect(shouldRevalidateCacheKey('list:p1', 3000, 4000)).toBe(true)
  })

  it('clears all stores on logout purge and builds instant detail previews from TaskItem', async () => {
    await writeOfflineRecord('metadata', 'u1', 'ws-1', 'meta', { loaded: true })
    await writeOfflineRecord('drafts', 'u1', 'ws-1', 'newTask', { title: 'draft' })
    await clearAllOfflineData()

    expect(await readOfflineRecord('metadata', 'u1', 'ws-1', 'meta')).toBeUndefined()
    expect(await readOfflineRecord('drafts', 'u1', 'ws-1', 'newTask')).toBeUndefined()

    const entity = {
      id: 't-1',
      number: 1,
      shortKey: 'ATLAS-1',
      displayKey: 'ATLAS-1',
      title: '测试任务',
      descriptionMd: '正文',
      projectId: 'p-1',
      projectName: 'NoaAtlas',
      stateId: 's-1',
      stateName: 'Open',
      stateCategory: 'Open',
      stateColor: '#3b82f6',
      priority: 'High',
      resolution: 'None',
      cycleIds: [],
      childCount: 0,
      closedChildCount: 0,
      createdAt: '2026-12-27T00:00:00Z',
      updatedAt: '2026-12-27T00:00:00Z'
    } as unknown as TaskItem
    const preview = buildTaskDetailFromEntity(entity)
    expect(preview.children).toEqual([])
    expect(preview.links).toEqual([])
    expect(preview.activities).toEqual([])
    expect(preview.aliases).toEqual(['ATLAS-1'])
  })
})
