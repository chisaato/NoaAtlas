import type { DropdownMenuItem } from '@nuxt/ui'
import type { ComputedRef, Ref } from 'vue'
import { getTaskRouteKey, type TaskDetail } from '~/types/atlas'
import { buildTaskMarkdownLink } from '~/utils/taskLinks'
import { getWorkspacePath, getWorkspaceTaskPath } from '~/utils/workspaceRoutes'

export function useTaskDetailActions(options: {
  task: () => TaskDetail
  primaryTaskKey: ComputedRef<string>
  onlineRestricted: ComputedRef<boolean>
  hasOtherProjects: ComputedRef<boolean>
  moveProjectModalOpen: Ref<boolean>
  deleteModalOpen: Ref<boolean>
  moveProjectLabel: ComputedRef<string>
  onPatchTargetCategory: (targetCategory: 'Open' | 'Closed') => void
}) {
  const toast = useToast()

  async function writeClipboard(text: string, title: string, description?: string) {
    if (typeof window === 'undefined' || !navigator.clipboard) return
    try {
      await navigator.clipboard.writeText(text)
      toast.add({ title, description, color: 'neutral' })
    } catch {
      toast.add({ title: '复制失败', color: 'error' })
    }
  }

  // 跳转首页星图并以当前任务为 Focus 根节点
  function openLinkedStarMap() {
    const task = options.task()
    const basePath = task.workspaceId ? getWorkspacePath(task.workspaceId) : '/'
    void navigateTo({ path: basePath, query: { view: 'starmap', rootTask: getTaskRouteKey(task) } })
  }

  async function copyTaskLink() {
    if (typeof window === 'undefined') return
    const task = options.task()
    const taskPath = task.workspaceId
      ? getWorkspaceTaskPath(task.workspaceId, getTaskRouteKey(task))
      : `/tasks/${encodeURIComponent(getTaskRouteKey(task))}`
    const url = `${window.location.origin}${taskPath}`
    await writeClipboard(url, '已复制任务链接', getTaskRouteKey(task))
  }

  async function copyTaskId() {
    await writeClipboard(options.primaryTaskKey.value, '已复制任务 ID', options.primaryTaskKey.value)
  }

  async function copyTaskMarkdown() {
    if (typeof window === 'undefined') return
    const md = buildTaskMarkdownLink(options.task(), window.location.origin)
    await writeClipboard(md, '已复制 Markdown 链接', options.primaryTaskKey.value)
  }

  const moreMenuItems = computed<DropdownMenuItem[][]>(() => {
    const task = options.task()
    const restricted = options.onlineRestricted.value
    const hasOthers = options.hasOtherProjects.value

    return [
      [
        {
          label: '复制任务链接',
          icon: 'i-lucide-link',
          onSelect: () => { void copyTaskLink() }
        },
        {
          label: '复制任务 ID',
          icon: 'i-lucide-hash',
          onSelect: () => { void copyTaskId() }
        },
        {
          label: '复制 Markdown 链接',
          icon: 'i-lucide-file-text',
          onSelect: () => { void copyTaskMarkdown() }
        }
      ],
      [
        {
          label: task.stateCategory === 'Closed' ? '重新打开任务' : '标记任务已完成',
          icon: task.stateCategory === 'Closed' ? 'i-lucide-rotate-ccw' : 'i-lucide-check-circle-2',
          onSelect: () => {
            options.onPatchTargetCategory(task.stateCategory === 'Closed' ? 'Open' : 'Closed')
          }
        },
        {
          label: options.moveProjectLabel.value,
          icon: 'i-lucide-folder-input',
          disabled: restricted || !hasOthers,
          onSelect: () => {
            if (restricted || !hasOthers) return
            options.moveProjectModalOpen.value = true
          }
        }
      ],
      [
        {
          label: restricted ? '删除任务（需联网操作）' : '删除任务',
          icon: 'i-lucide-trash-2',
          color: 'error',
          disabled: restricted,
          onSelect: () => {
            if (restricted) return
            options.deleteModalOpen.value = true
          }
        }
      ]
    ]
  })

  return {
    moreMenuItems,
    openLinkedStarMap,
    copyTaskLink,
    copyTaskId,
    copyTaskMarkdown
  }
}
