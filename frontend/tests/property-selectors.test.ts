import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it, vi } from 'vitest'
import type { PrincipalItem } from '../app/types/atlas'
import { createDebouncedController, SEARCH_DEBOUNCE_MS } from '../app/utils/debounce'
import {
  ASSIGNEE_NONE_VALUE,
  buildAssigneeSelectItems,
  buildStatePillStyle,
  filterAssigneeSelectItems,
  getPrincipalAvatarColor,
  getPrincipalInitial,
  getResolutionIconMeta,
  getSafeStateColor,
  PROPERTY_SELECT_UI,
  STATE_SELECT_UI
} from '../app/utils/propertySelectors'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

describe('propertySelectors & debounce pure helpers', () => {
  const principals: PrincipalItem[] = [
    { id: 'u-1', displayName: 'Alice', username: 'alice_dev', kind: 'Human', type: 'User', avatarUrl: null, createdAt: '2026-01-01T00:00:00Z' },
    { id: 'u-2', displayName: 'Bob', username: 'bob_pm', kind: 'Human', type: 'User', avatarUrl: null, createdAt: '2026-01-01T00:00:00Z' },
    { id: 'u-bot', displayName: 'Antigravity', username: 'agy_bot', kind: 'Agent', type: 'User', avatarUrl: null, createdAt: '2026-01-01T00:00:00Z' }
  ]

  it('pins current user right after unassigned with （指派给我） label and filters by name/@username/指派给我', () => {
    const items = buildAssigneeSelectItems(principals, 'u-2')
    expect(items.map(i => i.value)).toEqual([ASSIGNEE_NONE_VALUE, 'u-2', 'u-1', 'u-bot'])
    expect(items[0]?.isUnassigned).toBe(true)
    expect(items[1]?.label).toBe('Bob（指派给我）')
    expect(items[1]?.isCurrentUser).toBe(true)
    expect(items[3]?.label).toBe('Antigravity (Agent)')
    expect(items[3]?.kind).toBe('Agent')

    expect(filterAssigneeSelectItems(items, '@alice_dev').map(i => i.value)).toEqual(['u-1'])
    expect(filterAssigneeSelectItems(items, '指派给我').map(i => i.value)).toEqual(['u-2'])
    expect(filterAssigneeSelectItems(items, 'bot').map(i => i.value)).toEqual(['u-bot'])
    expect(filterAssigneeSelectItems(items, '')).toHaveLength(4)
  })

  it('debounces rapid schedule calls by 180ms and cancels cleanly', () => {
    vi.useFakeTimers()
    try {
      expect(SEARCH_DEBOUNCE_MS).toBe(180)
      const ctrl = createDebouncedController(SEARCH_DEBOUNCE_MS)
      const spy = vi.fn()

      ctrl.schedule(() => spy('a'))
      vi.advanceTimersByTime(100)
      ctrl.schedule(() => spy('ab'))
      vi.advanceTimersByTime(100)
      expect(spy).not.toHaveBeenCalled()

      vi.advanceTimersByTime(80)
      expect(spy).toHaveBeenCalledTimes(1)
      expect(spy).toHaveBeenCalledWith('ab')

      // cancel 清理未执行回调
      ctrl.schedule(() => spy('cancelled'))
      ctrl.cancel()
      vi.advanceTimersByTime(300)
      expect(spy).toHaveBeenCalledTimes(1)
    } finally {
      vi.useRealTimers()
    }
  })

  it('produces Jira soft-tinted pill styles and safe fallback colors', () => {
    expect(getSafeStateColor(null, 'Open')).toBe('#64748b')
    expect(getSafeStateColor('', 'Active')).toBe('#f59e0b')
    expect(getSafeStateColor(undefined, 'Closed')).toBe('#10b981')
    expect(getSafeStateColor('#6366f1', 'Open')).toBe('#6366f1')

    const style = buildStatePillStyle('#3b82f6', 'Active')
    expect(style.backgroundColor).toBe('color-mix(in srgb, #3b82f6 16%, transparent)')
    expect(style.borderColor).toBe('color-mix(in srgb, #3b82f6 36%, transparent)')
  })

  it('maps resolution semantic icons and deterministic avatar colors', () => {
    expect(getResolutionIconMeta('Completed').colorClass).toContain('emerald')
    expect(getResolutionIconMeta('Done').colorClass).toContain('emerald')
    expect(getResolutionIconMeta('NotPlanned').colorClass).toContain('amber')
    expect(getResolutionIconMeta('WontDo').colorClass).toContain('amber')
    expect(getResolutionIconMeta('Duplicate').colorClass).toContain('indigo')
    expect(getResolutionIconMeta('CannotRepro').colorClass).toContain('rose')
    expect(getResolutionIconMeta('Canceled').colorClass).toContain('slate')
    expect(getResolutionIconMeta('None').colorClass).toContain('muted')

    expect(getPrincipalAvatarColor('u-1')).toBe(getPrincipalAvatarColor('u-1'))
    expect(getPrincipalInitial('alice')).toBe('A')
    expect(getPrincipalInitial('  ')).toBe('?')
  })

  it('defines vertically centered and compact dropdown sizing without double padding', () => {
    expect(PROPERTY_SELECT_UI.content).toBe('min-w-44 p-0')
    expect(PROPERTY_SELECT_UI.content).not.toContain('min-w-56')
    expect(PROPERTY_SELECT_UI.content).not.toContain('p-1.5')
    expect(PROPERTY_SELECT_UI.viewport).toContain('p-1')
    expect(PROPERTY_SELECT_UI.item).toContain('items-center')
    expect(PROPERTY_SELECT_UI.item).toContain('min-h-9')
    expect(PROPERTY_SELECT_UI.itemLabel).toContain('items-center')
    expect(STATE_SELECT_UI.content).toBe('min-w-48 p-0')

    for (const iconFile of [
      'app/components/TaskPriorityIcon.vue',
      'app/components/TaskStateIcon.vue',
      'app/components/TaskResolutionIcon.vue'
    ]) {
      expect(readSource(iconFile), iconFile).toContain('inline-flex items-center justify-center')
    }
  })
})

describe('Semantic icons, debounced pickers, move-project modal & comment spacing guards', () => {
  it('wires TaskStateIcon, TaskResolutionIcon, TaskAssigneePicker, TaskMoveProjectModal and removes inline project switching', () => {
    const sidebar = readSource('app/components/TaskDetailSidebar.vue')
    const mobilePills = readSource('app/components/TaskDetailMobilePills.vue')
    const detail = readSource('app/components/TaskDetailView.vue')
    const assigneePicker = readSource('app/components/TaskAssigneePicker.vue')
    const labelPicker = readSource('app/components/TaskLabelPicker.vue')
    const moveModal = readSource('app/components/TaskMoveProjectModal.vue')
    const activityFeed = readSource('app/components/TaskActivityFeed.vue')
    const composer = readSource('app/components/TaskComposer.vue')
    const list = readSource('app/components/TaskListView.vue')
    const board = readSource('app/components/TaskBoardView.vue')

    // 180ms 防抖搜索统一复用 useDebouncedSearch 并在卸载时清理 timer
    const debouncedComposable = readSource('app/composables/useDebouncedSearch.ts')
    expect(debouncedComposable).toContain('createDebouncedController')
    expect(debouncedComposable).toContain('onBeforeUnmount')
    expect(assigneePicker).toContain('useDebouncedSearch()')
    expect(assigneePicker).toContain('filterAssigneeSelectItems')
    expect(assigneePicker).toContain('min-w-56')
    expect(assigneePicker).toContain('min-h-10')
    expect(labelPicker).toContain('useDebouncedSearch()')
    expect(moveModal).toContain('useDebouncedSearch()')
    // TaskMoveProjectModal 不在 confirm 时同步关闭弹窗，由父组件根据请求结果关闭
    expect(moveModal).not.toContain('emit(\'confirm\', selectedProjectId.value)\n  isOpen.value = false')
    expect(detail).toContain(':submitting="movingProject"')

    // 移动端与侧栏不再提供直接切换项目的下拉，侧栏项目只读，迁移收进独立弹窗
    expect(mobilePills).not.toContain('patchProject')
    expect(mobilePills).toContain('<TaskAssigneePicker')
    expect(sidebar).not.toContain('patchProject')
    expect(sidebar).toContain('currentProjectName')
    expect(sidebar).toContain('<TaskAssigneePicker')
    expect(sidebar).toContain('查看工作流')

    expect(detail).toContain('迁移到其他项目')
    expect(detail).toContain('<TaskMoveProjectModal')
    expect(detail).toContain('max-w-6xl')
    expect(moveModal).toContain('旧短 ID 会自动保留重定向')
    expect(moveModal).toContain('确认迁移')

    // 评论卡片去掉 pl-7 二次缩进
    expect(activityFeed).not.toContain('pl-7')
    expect(activityFeed).toContain('px-3.5 py-3 sm:px-4')

    // 新建任务仍保留项目选择器，列表/看板保留语义状态图标
    expect(composer).toContain('draft.projectId')
    expect(list).toContain('<TaskStateIcon')
    expect(board).toContain('<TaskStateIcon')

    for (const src of [sidebar, mobilePills, detail, assigneePicker, labelPicker, moveModal, activityFeed]) {
      expect(src).not.toMatch(/\bfetch\s*\(/)
      expect(src).not.toMatch(/\brounded-(xl|2xl)\b/)
    }
  })
})
