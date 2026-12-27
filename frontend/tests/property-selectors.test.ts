import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import type { PrincipalItem } from '../app/types/atlas'
import {
  ASSIGNEE_NONE_VALUE,
  buildAssigneeSelectItems,
  buildStatePillStyle,
  getPrincipalAvatarColor,
  getPrincipalInitial,
  getResolutionIconMeta,
  getSafeStateColor,
  PROPERTY_SELECT_UI
} from '../app/utils/propertySelectors'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

describe('propertySelectors pure helpers', () => {
  const principals: PrincipalItem[] = [
    { id: 'u-1', displayName: 'Alice', kind: 'Human', type: 'User' },
    { id: 'u-2', displayName: 'Bob', kind: 'Human', type: 'User' },
    { id: 'u-bot', displayName: 'Antigravity', kind: 'Agent', type: 'User' }
  ]

  it('pins current user right after unassigned with （指派给我） label', () => {
    const items = buildAssigneeSelectItems(principals, 'u-2')
    expect(items.map(i => i.value)).toEqual([ASSIGNEE_NONE_VALUE, 'u-2', 'u-1', 'u-bot'])
    expect(items[0]?.isUnassigned).toBe(true)
    expect(items[1]?.label).toBe('Bob（指派给我）')
    expect(items[1]?.isCurrentUser).toBe(true)
    expect(items[3]?.label).toBe('Antigravity (Agent)')
    expect(items[3]?.kind).toBe('Agent')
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

  it('defines spacious touch-friendly dropdown sizing (min-w-56 & min-h-10)', () => {
    expect(PROPERTY_SELECT_UI.content).toContain('min-w-56')
    expect(PROPERTY_SELECT_UI.item).toContain('min-h-10')
  })
})

describe('Semantic icons & property selector UI guards', () => {
  it('wires TaskStateIcon, TaskResolutionIcon, PrincipalAvatarBadge and colored slots across views', () => {
    const sidebar = readSource('app/components/TaskDetailSidebar.vue')
    const mobilePills = readSource('app/components/TaskDetailMobilePills.vue')
    const detail = readSource('app/components/TaskDetailView.vue')
    const composer = readSource('app/components/TaskComposer.vue')
    const list = readSource('app/components/TaskListView.vue')
    const board = readSource('app/components/TaskBoardView.vue')
    const stateIcon = readSource('app/components/TaskStateIcon.vue')
    const resIcon = readSource('app/components/TaskResolutionIcon.vue')
    const avatar = readSource('app/components/PrincipalAvatarBadge.vue')

    expect(stateIcon).toContain("category === 'Closed'")
    expect(stateIcon).toContain("category === 'Active'")
    expect(resIcon).toContain('getResolutionIconMeta')
    expect(avatar).toContain("kind === 'Agent'")

    expect(sidebar).toContain('PROPERTY_SELECT_UI')
    expect(sidebar).toContain('buildStatePillStyle')
    expect(sidebar).toContain('<TaskStateIcon')
    expect(sidebar).toContain('<TaskResolutionIcon')
    expect(sidebar).toContain('<PrincipalAvatarBadge')
    expect(sidebar).toContain('查看工作流')

    expect(detail).toContain('buildAssigneeSelectItems')
    expect(detail).toContain('<TaskDetailMobilePills')
    expect(mobilePills).toContain('PROPERTY_SELECT_UI')
    expect(mobilePills).toContain('<TaskStateIcon')
    expect(mobilePills).toContain('<PrincipalAvatarBadge')
    expect(mobilePills).toContain('查看工作流')

    expect(composer).toContain('PROPERTY_SELECT_UI')
    expect(composer).toContain('<TaskPriorityIcon')

    expect(list).toContain('<TaskStateIcon')
    expect(board).toContain('<TaskStateIcon')

    for (const src of [sidebar, mobilePills, detail, composer, stateIcon, resIcon, avatar]) {
      expect(src).not.toMatch(/\bfetch\s*\(/)
      expect(src).not.toMatch(/\brounded-(xl|2xl)\b/)
    }
  })
})
