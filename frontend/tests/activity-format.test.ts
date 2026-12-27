import { describe, expect, it } from 'vitest'
import {
  formatActivitySummary,
  formatLocalTimestamp,
  formatRelativeTime,
  getCoAuthorLabel,
  hasActivityDetail,
  isCommentActivity
} from '../app/utils/activityFormat'

describe('activityFormat', () => {
  it('resolves co-author attribution with explicit name priority and legacy fallback', () => {
    expect(getCoAuthorLabel({
      coAuthorName: 'Antigravity',
      coAuthorType: 'Agent',
      isAgentSummary: false,
      actorKind: 'Human'
    })).toBe('Antigravity')

    expect(getCoAuthorLabel({
      coAuthorName: null,
      coAuthorType: null,
      isAgentSummary: true,
      actorKind: 'Human'
    })).toBe('AI')

    expect(getCoAuthorLabel({
      coAuthorName: null,
      coAuthorType: null,
      isAgentSummary: false,
      actorKind: 'Human'
    })).toBeNull()
  })

  it('translates backend action codes and enum metadata without raw UUID leakage', () => {
    expect(formatActivitySummary({ action: 'CREATED', field: null, oldValue: null, newValue: null }))
      .toBe('创建了任务')
    expect(formatActivitySummary({ action: 'STATE_CHANGED', field: 'state', oldValue: 'Active', newValue: 'Closed' }))
      .toBe('将状态从「进行中」改为「已结束」')
    expect(formatActivitySummary({ action: 'UPDATED', field: 'resolution', oldValue: 'None', newValue: 'Canceled' }))
      .toBe('将完结原因从「未完结」改为「已取消」')
    expect(formatActivitySummary({ action: 'UPDATED', field: 'resolution', oldValue: 'None', newValue: 'NotPlanned' }))
      .toBe('将完结原因从「未完结」改为「暂不计划」')
    expect(formatActivitySummary({ action: 'UPDATED', field: 'priority', oldValue: 'Medium', newValue: 'High' }))
      .toBe('将优先级从「中」改为「高」')
    expect(formatActivitySummary({ action: 'MOVED_PROJECT', field: 'project', oldValue: 'OLD-1', newValue: 'ENG-12' }))
      .toBe('变更了所属项目（新编号 ENG-12）')
    expect(formatActivitySummary({ action: 'LINKED', field: '阻塞', oldValue: null, newValue: '01900000-0000-7000-8000-000000000099' }))
      .toBe('建立了「阻塞」关联')
    expect(formatActivitySummary({ action: 'UPDATED', field: 'parent', oldValue: null, newValue: '01900000-0000-7000-8000-000000000099' }))
      .toBe('变更了父任务')
    expect(formatActivitySummary({ action: 'UPDATED', field: 'subtask', oldValue: null, newValue: 'ATLAS-40' }))
      .toBe('添加了子任务 ATLAS-40')
  })

  it('distinguishes comments and activities with markdown details, and formats local timestamps', () => {
    expect(isCommentActivity({ action: 'COMMENTED' })).toBe(true)
    expect(isCommentActivity({ action: 'STATE_CHANGED' })).toBe(false)
    expect(hasActivityDetail({ detailMd: '收口摘要' })).toBe(true)
    expect(hasActivityDetail({ detailMd: '   ' })).toBe(false)

    const now = Date.parse('2026-12-28T10:00:00Z')
    expect(formatRelativeTime('2026-12-28T09:59:40Z', now)).toBe('刚刚')
    expect(formatRelativeTime('2026-12-28T09:45:00Z', now)).toBe('15 分钟前')
    expect(formatRelativeTime('2026-12-28T07:00:00Z', now)).toBe('3 小时前')
    expect(formatRelativeTime('2026-12-26T10:00:00Z', now)).toBe('2 天前')

    const oldIso = '2026-12-01T10:05:09Z'
    const d = new Date(oldIso)
    const expectedLocal = `${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')} ${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
    expect(formatRelativeTime(oldIso, now)).toBe(expectedLocal)
    expect(formatLocalTimestamp(oldIso)).toContain(`${d.getFullYear()}-`)
  })
})
