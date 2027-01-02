import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import type { TaskLabelItem } from '../app/types/atlas'
import { formatActivitySummary } from '../app/utils/activityFormat'
import {
  getProjectLabelsSettingsPath,
  SETTINGS_WORKSPACE_LABELS_PATH
} from '../app/utils/settingsNav'
import {
  groupLabelsForPicker,
  partitionLabelsByScope,
  sliceVisibleLabels,
  toggleLabelSelection
} from '../app/utils/taskLabels'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

function makeLabel(overrides: Partial<TaskLabelItem> & { id: string; name: string }): TaskLabelItem {
  return {
    workspaceId: 'ws-1',
    projectId: null,
    color: '#6366f1',
    description: null,
    groupKey: null,
    groupName: null,
    sortOrder: 50,
    scope: 'workspace',
    createdAt: '2026-12-27T00:00:00Z',
    updatedAt: '2026-12-27T00:00:00Z',
    ...overrides
  }
}

describe('TaskLabel pure helpers (exclusive groups, picker grouping, scope partition, overflow)', () => {
  const epic = makeLabel({ id: 'l-epic', name: 'Epic', groupKey: 'type', groupName: '类型', sortOrder: 10 })
  const bug = makeLabel({ id: 'l-bug', name: 'Bug', groupKey: 'TYPE', groupName: '类型', sortOrder: 20 })
  const ready = makeLabel({ id: 'l-ready', name: 'ready', sortOrder: 30 })
  const ios = makeLabel({ id: 'l-ios', name: 'iOS', projectId: 'p-1', scope: 'project', sortOrder: 40 })
  const all = [epic, bug, ready, ios]

  it('replaces existing label in the same exclusive group while preserving other labels', () => {
    let selected = toggleLabelSelection([], epic, all)
    expect(selected).toEqual(['l-epic'])

    selected = toggleLabelSelection(selected, ready, all)
    expect(selected).toEqual(['l-epic', 'l-ready'])

    // 勾选同互斥组 Bug（大小写不敏感匹配 TYPE vs type），自动替换 Epic，保留 ready
    selected = toggleLabelSelection(selected, bug, all)
    expect(selected).toEqual(['l-ready', 'l-bug'])

    // 再次点击 Bug 取消勾选
    selected = toggleLabelSelection(selected, bug, all)
    expect(selected).toEqual(['l-ready'])
  })

  it('groups labels into exclusive groups and ungrouped bucket with keyword filtering', () => {
    const groups = groupLabelsForPicker(all)
    expect(groups).toHaveLength(2)
    expect(groups[0]?.exclusive).toBe(true)
    expect(groups[0]?.title).toBe('类型')
    expect(groups[0]?.labels.map(l => l.name)).toEqual(['Epic', 'Bug'])
    expect(groups[1]?.exclusive).toBe(false)
    expect(groups[1]?.labels.map(l => l.name)).toEqual(['ready', 'iOS'])

    const filtered = groupLabelsForPicker(all, 'ios')
    expect(filtered).toHaveLength(1)
    expect(filtered[0]?.labels.map(l => l.name)).toEqual(['iOS'])
  })

  it('partitions labels by workspace and project scope', () => {
    const { workspaceLabels, projectLabels } = partitionLabelsByScope(all)
    expect(workspaceLabels.map(l => l.id)).toEqual(['l-epic', 'l-bug', 'l-ready'])
    expect(projectLabels.map(l => l.id)).toEqual(['l-ios'])
  })

  it('slices visible labels and computes overflow count', () => {
    expect(sliceVisibleLabels(null, 2)).toEqual({ visible: [], overflowCount: 0 })
    expect(sliceVisibleLabels([epic, bug], 2)).toEqual({ visible: [epic, bug], overflowCount: 0 })
    expect(sliceVisibleLabels(all, 2)).toEqual({ visible: [epic, bug], overflowCount: 2 })
  })

  it('formats LABELS_CHANGED activity summaries in natural Chinese', () => {
    expect(formatActivitySummary({ action: 'LABELS_CHANGED', oldValue: 'Epic', newValue: 'Bug' }))
      .toBe('将标签从「Epic」更新为「Bug」')
    expect(formatActivitySummary({ action: 'LABELS_CHANGED', oldValue: null, newValue: 'ready' }))
      .toBe('添加了标签「ready」')
    expect(formatActivitySummary({ action: 'LABELS_CHANGED', oldValue: 'needs-info', newValue: null }))
      .toBe('移除了标签「needs-info」')
    expect(formatActivitySummary({ action: 'LABELS_CHANGED' }))
      .toBe('更新了任务标签')
  })
})

describe('Label settings routes, components & full-view wiring guards', () => {
  it('exposes workspace and project label settings routes', () => {
    expect(SETTINGS_WORKSPACE_LABELS_PATH).toBe('/settings/workspace/labels')
    expect(getProjectLabelsSettingsPath('proj-1')).toBe('/settings/projects/proj-1/labels')
    expect(getProjectLabelsSettingsPath('a/b')).toBe('/settings/projects/a%2Fb/labels')
  })

  it('wires Workspace label set library and Project Template-First label set view with no raw fetch', () => {
    const wsPage = readSource('app/pages/w/[wsId]/settings/workspace/labels.vue')
    const projPage = readSource('app/pages/w/[wsId]/settings/projects/[id]/labels.vue')
    const badge = readSource('app/components/TaskLabelBadge.vue')
    const picker = readSource('app/components/TaskLabelPicker.vue')

    expect(wsPage).toContain('<WorkspaceSettingsShell')
    expect(wsPage).toContain('标签集模板')
    expect(projPage).toContain('<ProjectSettingsShell')
    expect(projPage).toContain('套用标签集模板')
    expect(projPage).toContain('<TemplateMigrationModal')
    expect(projPage).toContain('SETTINGS_WORKSPACE_LABELS_PATH')
    expect(projPage).not.toContain('api.createLabel(')

    for (const src of [wsPage, projPage, badge, picker]) {
      expect(src).not.toMatch(/\bfetch\s*\(/)
      expect(src).not.toMatch(/\brounded-(xl|2xl)\b/)
    }
  })

  it('integrates TaskLabelBadge and TaskLabelPicker across list, board, detail, and composer', () => {
    expect(readSource('app/components/TaskListView.vue')).toContain('<TaskLabelBadge')
    expect(readSource('app/components/TaskBoardView.vue')).toContain('<TaskLabelBadge')
    expect(readSource('app/components/TaskDetailView.vue')).toContain('<TaskDetailSidebar')
    expect(readSource('app/components/TaskDetailSidebar.vue')).toContain('<TaskLabelPicker')
    expect(readSource('app/components/TaskComposer.vue')).toContain('<TaskLabelPicker')
  })
})
