import type { CycleItem, ProjectItem, TaskDetail } from '~/types/atlas'
import { toTaskEntity } from '~/composables/useAtlasCache'
import type { WorkspaceMetadata } from '~/composables/useAtlasWorkspace'

interface TaskCreationCacheTarget {
  writeCachedTaskDetail: (detail: TaskDetail) => Promise<void> | void
  markRevalidated: (key: string) => void
  prependTaskToCachedLists: (projectId: string, item: ReturnType<typeof toTaskEntity>) => Promise<void> | void
  writeCachedMeta: (meta: WorkspaceMetadata) => Promise<void> | void
}

/**
 * 任务创建成功后同步预热详情缓存与列表缓存，并乐观递增侧栏计数，
 * 使详情页跳转无需等待 metadata 全量刷新。
 */
export function warmCreatedTaskCache(
  cache: TaskCreationCacheTarget,
  metaRef: { value: WorkspaceMetadata },
  created: TaskDetail
) {
  void cache.writeCachedTaskDetail(created)
  cache.markRevalidated(`detail:${created.id}`)
  void cache.prependTaskToCachedLists(created.projectId, toTaskEntity(created))

  const nextProjects: ProjectItem[] = metaRef.value.projects.map(p =>
    p.id === created.projectId
      ? { ...p, taskCount: (p.taskCount ?? 0) + 1 }
      : p
  )
  const cycleSet = new Set(created.cycleIds ?? [])
  const nextCycles: CycleItem[] = cycleSet.size > 0
    ? metaRef.value.cycles.map(c =>
        cycleSet.has(c.id)
          ? { ...c, taskCount: (c.taskCount ?? 0) + 1 }
          : c
      )
    : metaRef.value.cycles

  metaRef.value = {
    ...metaRef.value,
    projects: nextProjects,
    cycles: nextCycles
  }
  void cache.writeCachedMeta(metaRef.value)
}
