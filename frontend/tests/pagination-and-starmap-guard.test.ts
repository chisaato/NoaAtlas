import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  buildListTasksQuery,
  buildStarMapQuery,
  buildTaskActivitiesQuery
} from '../app/composables/useAtlasApi'
import {
  clampPageNumber,
  DEFAULT_LIST_PAGE_SIZE,
  normalizeListPageSize
} from '../app/api/tasks'
import { buildTaskQueryCacheKey } from '../app/composables/useAtlasCache'
import { createEmptyStarMapGraph, normalizeStarMapGraph } from '../app/types/atlas'
import { mapSortFieldToServer } from '../app/utils/taskSorting'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

describe('Cursor pagination API query builders & StarMap normalization', () => {
  it('builds /api/tasks query parameters for cursor pagination and sorting', () => {
    const query = buildListTasksQuery({
      projectId: 'p-1',
      includeSubtree: true,
      category: 'Closed',
      limit: 30,
      cursor: 'eyJ2IjoiMTIzIn0',
      sortBy: 'updatedAt',
      sortDir: 'desc',
      includeTotal: false
    })
    const params = new URLSearchParams(query)
    expect(params.get('projectId')).toBe('p-1')
    expect(params.get('includeSubtree')).toBe('true')
    expect(params.get('category')).toBe('Closed')
    expect(params.get('limit')).toBe('30')
    expect(params.get('cursor')).toBe('eyJ2IjoiMTIzIn0')
    expect(params.get('sortBy')).toBe('updatedAt')
    expect(params.get('sortDir')).toBe('desc')
    expect(params.get('includeTotal')).toBe('false')
  })

  it('builds /api/tasks page-mode query without cursor and clamps/normalizes page inputs', () => {
    expect(DEFAULT_LIST_PAGE_SIZE).toBe(20)
    expect(normalizeListPageSize(20)).toBe(20)
    expect(normalizeListPageSize(50)).toBe(50)
    expect(normalizeListPageSize(100)).toBe(100)
    expect(normalizeListPageSize(35)).toBe(20)
    expect(normalizeListPageSize(undefined)).toBe(20)

    expect(clampPageNumber(0, 5)).toBe(1)
    expect(clampPageNumber(3, 5)).toBe(3)
    expect(clampPageNumber(99, 5)).toBe(5)
    expect(clampPageNumber(Number.NaN, 5)).toBe(1)

    const pageQuery = buildListTasksQuery({
      projectId: 'p-1',
      page: 2,
      limit: 20,
      cursor: 'should-be-ignored',
      includeTotal: true
    })
    const params = new URLSearchParams(pageQuery)
    expect(params.get('page')).toBe('2')
    expect(params.get('limit')).toBe('20')
    expect(params.get('cursor')).toBeNull()

    const keyP1 = buildTaskQueryCacheKey({
      scopeKind: 'project',
      scopeId: 'p-1',
      quickFilter: 'all',
      readyOnly: false,
      appliedJql: '',
      searchText: '',
      displayMode: 'list',
      page: 1,
      limit: 20
    })
    const keyP2 = buildTaskQueryCacheKey({
      scopeKind: 'project',
      scopeId: 'p-1',
      quickFilter: 'all',
      readyOnly: false,
      appliedJql: '',
      searchText: '',
      displayMode: 'list',
      page: 2,
      limit: 20
    })
    expect(keyP1).toContain('page=1&limit=20')
    expect(keyP2).toContain('page=2&limit=20')
    expect(keyP1).not.toBe(keyP2)
  })

  it('builds /api/tasks/{id}/activities and /api/starmap query parameters', () => {
    const actParams = new URLSearchParams(buildTaskActivitiesQuery({ cursor: 'abc', limit: 30 }))
    expect(actParams.get('cursor')).toBe('abc')
    expect(actParams.get('limit')).toBe('30')

    const mapParams = new URLSearchParams(buildStarMapQuery({
      projectId: 'p-1',
      includeClosed: false,
      maxNodes: 150,
      maxDepth: 3
    }))
    expect(mapParams.get('projectId')).toBe('p-1')
    expect(mapParams.get('includeClosed')).toBe('false')
    expect(mapParams.get('maxNodes')).toBe('150')
    expect(mapParams.get('maxDepth')).toBe('3')
  })

  it('maps UI sort fields to backend-supported sortBy values', () => {
    expect(mapSortFieldToServer('updatedAt')).toBe('updatedAt')
    expect(mapSortFieldToServer('createdAt')).toBe('createdAt')
    expect(mapSortFieldToServer('number')).toBe('number')
    expect(mapSortFieldToServer('priority')).toBe('updatedAt')
    expect(mapSortFieldToServer('state')).toBe('updatedAt')
  })

  it('normalizes legacy cached StarMapGraph without guard metadata', () => {
    const empty = createEmptyStarMapGraph()
    expect(empty).toEqual({
      nodes: [],
      edges: [],
      totalNodeCount: 0,
      truncated: false,
      omittedClosedCount: 0,
      appliedMaxNodes: 150,
      mode: 'overview',
      isCached: false,
      cachedAt: null,
      windowDays: 30,
      maxFanoutPerNode: 12,
      omittedFanoutCount: 0,
      snapshotStatus: null,
      snapshotRequestedAt: null,
      snapshotStartedAt: null,
      snapshotCompletedAt: null,
      snapshotError: null
    })

    const legacy = normalizeStarMapGraph({
      nodes: [{ id: 'n-1' }] as unknown as ReturnType<typeof createEmptyStarMapGraph>['nodes'],
      edges: []
    })
    expect(legacy.totalNodeCount).toBe(1)
    expect(legacy.truncated).toBe(false)
    expect(legacy.omittedClosedCount).toBe(0)
    expect(legacy.appliedMaxNodes).toBe(150)
  })
})

describe('Frontend views pagination, StarMap guard & style constraints', () => {
  const touchedViewFiles = [
    'app/pages/index.vue',
    'app/components/TaskListView.vue',
    'app/components/TaskBoardView.vue',
    'app/components/StarMapCanvas.vue',
    'app/pages/tasks/[id].vue',
    'app/components/TaskDetailView.vue',
    'app/components/TaskActivityFeed.vue'
  ]

  it('enforces no raw fetch() and no rounded-xl/rounded-2xl in updated views', () => {
    for (const file of touchedViewFiles) {
      const src = readSource(file)
      expect(src).not.toMatch(/\bfetch\s*\(/)
      expect(src).not.toMatch(/\brounded-(xl|2xl)\b/)
    }
  })

  it('TaskListView uses UPagination page bar and removes IntersectionObserver infinite scroll', () => {
    const src = readSource('app/components/TaskListView.vue')
    expect(src).toContain('<UPagination')
    expect(src).toContain('条/页')
    expect(src).toContain('跳至')
    expect(src).not.toContain('IntersectionObserver')
    expect(src).not.toContain('加载更多')
  })

  it('TaskBoardView and useWorkspaceTaskFeed limit Closed column to 30 items with per-column pagination', () => {
    const boardSrc = readSource('app/components/TaskBoardView.vue')
    const feedSrc = readSource('app/composables/useWorkspaceTaskFeed.ts')
    expect(boardSrc).toContain('columnPagination')
    expect(boardSrc).toContain("emit('loadMoreColumn', col.category)")
    expect(boardSrc).toContain('加载更多已结束任务')
    expect(feedSrc).toContain('BOARD_CLOSED_COLUMN_PAGE_SIZE = 30')
    expect(feedSrc).toContain('loadMoreBoardColumn')
  })

  it('StarMapCanvas defaults includeClosed=false and displays guard notice for omittedClosedCount/truncated', () => {
    const canvasSrc = readSource('app/components/StarMapCanvas.vue')
    const feedSrc = readSource('app/composables/useWorkspaceTaskFeed.ts')
    const barSrc = readSource('app/components/StarMapControlBar.vue')
    const viewSrc = readSource('app/composables/useStarMapView.ts')
    const utilSrc = readSource('app/utils/starMapView.ts')
    expect(feedSrc).toContain('const starMapIncludeClosed = starMapView.includeClosed')
    expect(viewSrc).toContain("useState<boolean>('atlas-starmap-include-closed', () => false)")
    expect(canvasSrc).toContain('StarMapControlBar')
    expect(barSrc).toContain('显示已关闭')
    expect(barSrc).toContain('graph.truncated')
    expect(utilSrc).toContain('graph.omittedClosedCount')
    expect(utilSrc).toContain('graph.appliedMaxNodes')
  })

  it('TaskActivityFeed and useTaskDetailSession support loading older activities with scroll preservation', () => {
    const feedSrc = readSource('app/components/TaskActivityFeed.vue')
    const sessionSrc = readSource('app/composables/useTaskDetailSession.ts')
    expect(feedSrc).toContain('加载更早动态')
    expect(feedSrc).toContain('pendingScrollRestore')
    expect(feedSrc).toContain('overflow-anchor: none')
    expect(sessionSrc).toContain('api.listTaskActivities(')
    expect(sessionSrc).toContain('activitiesHasMore')
    expect(sessionSrc).toContain('activitiesNextCursor')
  })
})
