import type { TaskDetail } from '~/types/atlas'
import {
  clearTaskDetailDraft,
  mergeTaskDetailWithDraft,
  readScrollPosition,
  readTaskDetailDraft,
  writeScrollPosition,
  writeTaskDetailDraft,
  type TaskDetailDirtyField
} from '~/utils/pagePersistence'

export interface UseTaskDetailDraftOptions {
  task: Ref<TaskDetail>
  serverResetSeq: Ref<number>
  scrollContainerRef: Ref<HTMLElement | null>
  onTaskSwitch?: (info: { hasChildDraft: boolean }) => void
}

/**
 * 深模块：收拢任务详情本地草稿持久化、dirty 字段防 SWR 冲刷、任务切换水合与滚动位置记忆。
 */
export function useTaskDetailDraft(options: UseTaskDetailDraftOptions) {
  const cache = useAtlasCache()

  const titleDraft = ref('')
  const descDraft = ref('')
  const shortKeyDraft = ref('')
  const commentDraft = ref('')
  const childTitleDraft = ref('')
  const dirtyFields = ref<Set<TaskDetailDirtyField>>(new Set())
  const currentLoadedTaskId = ref<string | null>(null)

  function persistDetailDraft() {
    const ns = cache.resolveNamespace()
    const taskId = options.task.value.id
    if (!ns || !taskId) return
    writeTaskDetailDraft(ns.userId, ns.workspaceId, taskId, {
      title: titleDraft.value,
      descriptionMd: descDraft.value,
      comment: commentDraft.value,
      childTitle: childTitleDraft.value,
      dirtyFields: Array.from(dirtyFields.value),
      updatedAt: Date.now()
    })
  }

  function setFieldDirty(field: TaskDetailDirtyField, dirty: boolean) {
    const next = new Set(dirtyFields.value)
    if (dirty) {
      next.add(field)
    } else {
      next.delete(field)
    }
    dirtyFields.value = next
    persistDetailDraft()
  }

  function captureScrollPosition() {
    const ns = cache.resolveNamespace()
    const el = options.scrollContainerRef.value
    const taskId = options.task.value.id
    if (!ns || !el || !taskId) return
    writeScrollPosition(ns.userId, ns.workspaceId, `task:${taskId}`, {
      top: el.scrollTop,
      left: el.scrollLeft
    })
  }

  watch(
    () => options.serverResetSeq.value,
    (nextSeq, prevSeq) => {
      if (!nextSeq || nextSeq === prevSeq) return
      dirtyFields.value = new Set()
      titleDraft.value = options.task.value.title
      descDraft.value = options.task.value.descriptionMd ?? ''
      const ns = cache.resolveNamespace()
      if (ns && options.task.value.id) {
        clearTaskDetailDraft(ns.userId, ns.workspaceId, options.task.value.id)
      }
    }
  )

  watch(
    () => options.task.value,
    (t) => {
      const ns = cache.resolveNamespace()
      const isTaskSwitch = currentLoadedTaskId.value !== t.id
      if (isTaskSwitch) {
        currentLoadedTaskId.value = t.id
        const saved = ns ? readTaskDetailDraft(ns.userId, ns.workspaceId, t.id) : null
        const merged = mergeTaskDetailWithDraft(t, saved)
        titleDraft.value = merged.title
        descDraft.value = merged.descriptionMd
        commentDraft.value = merged.comment
        childTitleDraft.value = merged.childTitle
        dirtyFields.value = new Set(merged.dirtyFields)
        shortKeyDraft.value = t.shortKey ?? ''
        options.onTaskSwitch?.({ hasChildDraft: Boolean(childTitleDraft.value.trim()) })
        if (ns) {
          const scrollPos = readScrollPosition(ns.userId, ns.workspaceId, `task:${t.id}`)
          if (scrollPos) {
            void nextTick(() => {
              if (options.scrollContainerRef.value) {
                options.scrollContainerRef.value.scrollTop = scrollPos.top
              }
            })
          }
        }
        return
      }

      // 同一任务 SWR 回源刷新：绝不覆盖处于 dirty 状态的本地草稿
      if (!dirtyFields.value.has('title')) {
        titleDraft.value = t.title
      }
      if (!dirtyFields.value.has('description')) {
        descDraft.value = t.descriptionMd ?? ''
      }
      shortKeyDraft.value = t.shortKey ?? ''
    },
    { immediate: true }
  )

  const shortKeyDirty = computed(() => {
    const next = shortKeyDraft.value.trim().toUpperCase()
    return Boolean(next) && next !== (options.task.value.shortKey ?? '')
  })

  return {
    titleDraft,
    descDraft,
    shortKeyDraft,
    commentDraft,
    childTitleDraft,
    dirtyFields,
    shortKeyDirty,
    setFieldDirty,
    captureScrollPosition
  }
}
