import { describe, expect, it } from 'vitest'
import {
  COMPOSER_NONE_VALUE,
  getComposerTargetMode,
  isComposerSubmitShortcut,
  resetComposerDraftAfterCreate
} from '../app/utils/taskComposer'
import {
  buildLinkOptionItems,
  buildTaskMarkdownLink,
  getLinkArrow,
  parseLinkOptionValue
} from '../app/utils/taskLinks'
import type { TaskLinkTypeItem } from '../app/types/atlas'

describe('taskLinks 与 taskComposer 纯函数规则', () => {
  it('按视口宽度分流 PC 宽弹窗与移动端整页编辑器', () => {
    expect(getComposerTargetMode(767)).toBe('page')
    expect(getComposerTargetMode(390)).toBe('page')
    expect(getComposerTargetMode(768)).toBe('modal')
    expect(getComposerTargetMode(1440)).toBe('modal')
  })

  it('连续添加成功后清空内容字段但保留项目、优先级与 Cycle', () => {
    const draft = {
      title: '实现方向化关联',
      descriptionMd: '补充双向文案',
      emoji: '🚀',
      projectId: 'proj-1',
      priority: 'High' as const,
      cycleId: 'cycle-2',
      continuousAdd: true
    }
    const next = resetComposerDraftAfterCreate(draft)
    expect(next.title).toBe('')
    expect(next.descriptionMd).toBe('')
    expect(next.emoji).toBe(COMPOSER_NONE_VALUE)
    expect(next.projectId).toBe('proj-1')
    expect(next.priority).toBe('High')
    expect(next.cycleId).toBe('cycle-2')
    expect(next.continuousAdd).toBe(true)
  })

  it('仅 Cmd/Ctrl + Enter（非输入法组合）触发快捷提交', () => {
    expect(isComposerSubmitShortcut({ key: 'Enter', metaKey: true, ctrlKey: false })).toBe(true)
    expect(isComposerSubmitShortcut({ key: 'Enter', metaKey: false, ctrlKey: true })).toBe(true)
    expect(isComposerSubmitShortcut({ key: 'Enter', metaKey: false, ctrlKey: false })).toBe(false)
    expect(isComposerSubmitShortcut({ key: 'c', metaKey: true, ctrlKey: false })).toBe(false)
    expect(isComposerSubmitShortcut({ key: 'v', metaKey: false, ctrlKey: true })).toBe(false)
    expect(isComposerSubmitShortcut({ key: 'a', metaKey: false, ctrlKey: true })).toBe(false)
    expect(isComposerSubmitShortcut({ key: 'Control', metaKey: false, ctrlKey: true })).toBe(false)
    expect(isComposerSubmitShortcut({ key: 'Enter', metaKey: true, ctrlKey: false, isComposing: true })).toBe(false)
    expect(isComposerSubmitShortcut({ key: 'Enter', metaKey: false, ctrlKey: true, keyCode: 229 })).toBe(false)
  })

  it('展开启用中的关联类型为双向/对称选项并跳过停用项', () => {
    const items: TaskLinkTypeItem[] = [
      {
        id: '1',
        key: 'blocks',
        name: '阻塞',
        outwardLabel: '阻塞',
        inwardLabel: '依赖于（被阻塞）',
        semantics: 'Blocking',
        enforceAcyclic: true,
        color: '#f59e0b',
        isSystem: true,
        isEnabled: true,
        sortOrder: 1,
        usageCount: 2
      },
      {
        id: '2',
        key: 'relates_to',
        name: '关联',
        outwardLabel: '关联',
        inwardLabel: '关联',
        semantics: 'Symmetric',
        enforceAcyclic: false,
        color: '#64748b',
        isSystem: true,
        isEnabled: true,
        sortOrder: 2,
        usageCount: 0
      },
      {
        id: '3',
        key: 'disabled_type',
        name: '停用',
        outwardLabel: '停用',
        inwardLabel: '被停用',
        semantics: 'Directed',
        enforceAcyclic: false,
        color: '#999999',
        isSystem: false,
        isEnabled: false,
        sortOrder: 3,
        usageCount: 0
      }
    ]

    const options = buildLinkOptionItems(items)
    expect(options.map(o => `${o.value}:${o.label}`)).toEqual([
      'blocks:Outward:阻塞',
      'blocks:Inward:依赖于（被阻塞）',
      'relates_to:Symmetric:关联'
    ])
    expect(parseLinkOptionValue('blocks:Inward')).toEqual({ linkTypeKey: 'blocks', direction: 'Inward' })
    expect(parseLinkOptionValue('relates_to:Symmetric')).toEqual({ linkTypeKey: 'relates_to', direction: 'Symmetric' })
  })

  it('箭头符号与 Markdown 链接格式化正确', () => {
    expect(getLinkArrow('Outward')).toBe('→')
    expect(getLinkArrow('Inward')).toBe('←')
    expect(getLinkArrow('Symmetric')).toBe('↔')

    expect(
      buildTaskMarkdownLink(
        { id: 'u1', number: 12, shortKey: 'ATLAS-12', title: '修复关联方向' },
        'https://atlas.example.com'
      )
    ).toBe('[ATLAS-12 修复关联方向](https://atlas.example.com/tasks/ATLAS-12)')
  })
})
