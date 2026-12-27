import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  buildListTasksQuery,
  buildStarMapQuery,
  buildTaskActivitiesQuery
} from '../app/composables/useAtlasApi'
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
      appliedMaxNodes: 150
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

  it('TaskListView supports IntersectionObserver infinite scroll and manual fallback', () => {
    const src = readSource('app/components/TaskListView.vue')
    expect(src).toContain('IntersectionObserver')
    expect(src).toContain("emit('loadMore')")
    expect(src).toContain('加载更多')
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
    expect(feedSrc).toContain('const starMapIncludeClosed = ref(false)')
    expect(canvasSrc).toContain('显示已关闭')
    expect(canvasSrc).toContain('graph.truncated')
    expect(canvasSrc).toContain('graph.omittedClosedCount')
    expect(canvasSrc).toContain('graph.appliedMaxNodes')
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
