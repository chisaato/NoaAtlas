import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import type {
  LabelSetItem,
  ProjectLabelSetMigrationPreview,
  ProjectWorkflowMigrationPreview,
  WorkflowItem
} from '../app/types/atlas'
import {
  getProjectWorkflowSettingsPath,
  SETTINGS_WORKSPACE_WORKFLOWS_PATH
} from '../app/utils/settingsNav'
import {
  areAllStateMappingsValid,
  buildInitialLabelMappings,
  buildInitialStateMappings,
  buildWorkflowTransitionMatrix,
  canTransitionState,
  formatStrictTransitionHint,
  getAllowedTargetStates,
  resolveInheritedLabelSet,
  resolveInheritedWorkflow
} from '../app/utils/workflowTransitions'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

const strictDevWorkflow: WorkflowItem = {
  id: 'wf-dev',
  workspaceId: null,
  key: 'dev',
  name: '研发五态',
  description: null,
  strictTransitions: true,
  isSystem: true,
  usageCount: 2,
  isWorkspaceDefault: false,
  states: [
    { id: 's-todo', name: '待办', category: 'Open', color: '#64748b', sortOrder: 10, isDefault: true },
    { id: 's-dev', name: '开发中', category: 'Active', color: '#3b82f6', sortOrder: 20, isDefault: false },
    { id: 's-review', name: '评审中', category: 'Active', color: '#8b5cf6', sortOrder: 30, isDefault: false },
    { id: 's-qa', name: '测试中', category: 'Active', color: '#f59e0b', sortOrder: 40, isDefault: false },
    { id: 's-done', name: '已完成', category: 'Closed', color: '#10b981', sortOrder: 50, isDefault: false }
  ],
  transitions: [
    { id: 't1', fromStateId: 's-todo', toStateId: 's-dev', name: null },
    { id: 't2', fromStateId: 's-dev', toStateId: 's-review', name: null },
    { id: 't3', fromStateId: 's-review', toStateId: 's-qa', name: null },
    { id: 't4', fromStateId: 's-review', toStateId: 's-dev', name: null },
    { id: 't5', fromStateId: 's-qa', toStateId: 's-done', name: null }
  ]
}

const looseWorkflow: WorkflowItem = {
  ...strictDevWorkflow,
  id: 'wf-simple',
  key: 'simple',
  strictTransitions: false,
  transitions: []
}

describe('workflowTransitions pure helpers', () => {
  it('enforces transition edges in strict mode and allows all transitions in loose mode', () => {
    expect(canTransitionState(strictDevWorkflow, 's-todo', 's-dev')).toBe(true)
    expect(canTransitionState(strictDevWorkflow, 's-todo', 's-done')).toBe(false)
    expect(canTransitionState(strictDevWorkflow, 's-todo', 's-todo')).toBe(true)
    expect(canTransitionState(looseWorkflow, 's-todo', 's-done')).toBe(true)

    const allowedFromReview = getAllowedTargetStates(strictDevWorkflow, 's-review')
    expect(allowedFromReview.map(s => s.id)).toEqual(['s-dev', 's-review', 's-qa'])

    const allowedLoose = getAllowedTargetStates(looseWorkflow, 's-todo')
    expect(allowedLoose).toHaveLength(5)
  })

  it('builds transition adjacency matrix and readable strict hint', () => {
    const matrix = buildWorkflowTransitionMatrix(strictDevWorkflow)
    expect(Array.from(matrix.get('s-review') ?? [])).toEqual(['s-qa', 's-dev'])
    expect(Array.from(matrix.get('s-done') ?? [])).toEqual([])

    const hint = formatStrictTransitionHint(strictDevWorkflow, 's-todo', '已完成')
    expect(hint).toContain('「已完成」')
    expect(hint).toContain('「开发中」')
  })

  it('builds and validates initial workflow/label-set migration mappings', () => {
    const wfPreview: ProjectWorkflowMigrationPreview = {
      projectId: 'p-1',
      currentWorkflowId: 'wf-1',
      currentWorkflowName: '旧工作流',
      targetWorkflowId: 'wf-2',
      targetWorkflowName: '新工作流',
      affectedProjectIds: ['p-1', 'p-child'],
      totalAffectedTasks: 5,
      items: [
        { oldStateId: 'o1', oldStateName: '待办', oldCategory: 'Open', oldColor: '#64748b', taskCount: 3, suggestedTargetStateId: 'n1' },
        { oldStateId: 'o2', oldStateName: '完成', oldCategory: 'Closed', oldColor: '#10b981', taskCount: 2, suggestedTargetStateId: 'n2' }
      ],
      targetStates: [
        { id: 'n1', name: '新建', category: 'Open', color: '#64748b', sortOrder: 10, isDefault: true },
        { id: 'n2', name: '已关闭', category: 'Closed', color: '#10b981', sortOrder: 20, isDefault: false }
      ]
    }
    const wfMappings = buildInitialStateMappings(wfPreview)
    expect(wfMappings).toEqual({ o1: 'n1', o2: 'n2' })
    expect(areAllStateMappingsValid(wfPreview, wfMappings)).toBe(true)
    expect(areAllStateMappingsValid(wfPreview, { o1: 'n1', o2: 'invalid' })).toBe(false)

    const lsPreview: ProjectLabelSetMigrationPreview = {
      projectId: 'p-1',
      currentLabelSetId: 'ls-1',
      currentLabelSetName: '旧标签集',
      targetLabelSetId: 'ls-2',
      targetLabelSetName: '新标签集',
      affectedProjectIds: ['p-1'],
      totalAffectedTasks: 2,
      items: [
        { oldLabelId: 'ol-1', oldLabelName: 'Bug', oldColor: '#ef4444', oldGroupKey: 'type', taskCount: 1, suggestedTargetLabelId: 'nl-1' },
        { oldLabelId: 'ol-2', oldLabelName: 'Legacy', oldColor: '#64748b', oldGroupKey: null, taskCount: 1, suggestedTargetLabelId: null }
      ],
      targetLabels: []
    }
    expect(buildInitialLabelMappings(lsPreview)).toEqual({
      'ol-1': 'nl-1',
      'ol-2': null
    })
  })

  it('resolves inherited workflow and label set from parent project or workspace default rather than stale override', () => {
    const wsDefaultWf: WorkflowItem = { ...looseWorkflow, id: 'wf-default', isWorkspaceDefault: true }
    const todoWf: WorkflowItem = { ...looseWorkflow, id: 'wf-todo', key: 'todo', isWorkspaceDefault: false }
    const workflows = [strictDevWorkflow, wsDefaultWf, todoWf]

    const parentProject = {
      id: 'p-parent',
      effectiveWorkflowId: 'wf-dev',
      effectiveWorkflow: { id: 'wf-dev', key: 'dev', name: '研发五态', strictTransitions: true, states: [] },
      effectiveLabelSetId: 'ls-parent'
    }

    // 子项目切回继承时，优先继承父项目的 effectiveWorkflow，而非自身旧覆盖或工作区默认
    expect(resolveInheritedWorkflow({ parentId: 'p-parent', isImplicit: false }, [parentProject], workflows)?.id).toBe('wf-dev')
    // 根正式项目切回继承时，回落工作区默认工作流
    expect(resolveInheritedWorkflow({ parentId: null, isImplicit: false }, [parentProject], workflows)?.id).toBe('wf-default')
    // 隐式速记本回落 todo
    expect(resolveInheritedWorkflow({ parentId: null, isImplicit: true }, [parentProject], workflows)?.id).toBe('wf-todo')

    const labelSets: LabelSetItem[] = [
      { id: 'ls-default', workspaceId: 'ws-1', name: '默认标签集', description: null, isDefault: true, usageCount: 1, labels: [], createdAt: '', updatedAt: '' },
      { id: 'ls-parent', workspaceId: 'ws-1', name: '父项目标签集', description: null, isDefault: false, usageCount: 1, labels: [], createdAt: '', updatedAt: '' }
    ]
    expect(resolveInheritedLabelSet({ parentId: 'p-parent' }, [parentProject], labelSets)?.id).toBe('ls-parent')
    expect(resolveInheritedLabelSet({ parentId: null }, [parentProject], labelSets)?.id).toBe('ls-default')
  })
})

describe('Template-First UI guards & strict transition wiring', () => {
  it('registers workflow template routes and keeps Project Settings strictly Template-First', () => {
    expect(SETTINGS_WORKSPACE_WORKFLOWS_PATH).toBe('/settings/workspace/workflows')
    expect(getProjectWorkflowSettingsPath('proj-1')).toBe('/settings/projects/proj-1/workflow')

    const projGeneral = readSource('app/pages/w/[wsId]/settings/projects/[id]/index.vue')
    const projWorkflow = readSource('app/pages/w/[wsId]/settings/projects/[id]/workflow.vue')
    const projLabels = readSource('app/pages/w/[wsId]/settings/projects/[id]/labels.vue')

    // 项目常规设置不再直接传 workflowId 绕过迁移
    expect(projGeneral).not.toContain('clearWorkflowId')
    expect(projGeneral).toContain('getProjectWorkflowSettingsPath')

    // 项目工作流/标签集页面纯套用 + 迁移弹窗，零项目内联私建入口
    expect(projWorkflow).toContain('<TemplateMigrationModal')
    expect(projWorkflow).toContain('previewProjectWorkflowMigration')
    expect(projWorkflow).not.toContain('api.createWorkflow(')
    expect(projWorkflow).not.toContain('api.updateWorkflow(')

    expect(projLabels).toContain('<TemplateMigrationModal')
    expect(projLabels).toContain('previewProjectLabelSetMigration')
    expect(projLabels).not.toContain('api.createLabel(')
    expect(projLabels).not.toContain('api.updateLabel(')
  })

  it('wires strict transition checks into TaskDetailView, TaskBoardView, and useWorkspaceTaskFeed', () => {
    expect(readSource('app/components/TaskDetailView.vue')).toContain('getAllowedTargetStates')
    expect(readSource('app/components/TaskBoardView.vue')).toContain('canTransitionState')
    expect(readSource('app/composables/useWorkspaceTaskFeed.ts')).toContain('getAllowedTargetStates')
  })

  it('enforces no raw fetch() and no rounded-xl/rounded-2xl in all new template files', () => {
    const files = [
      'app/pages/settings/workspace/workflows.vue',
      'app/pages/settings/workspace/labels.vue',
      'app/pages/settings/projects/[id]/workflow.vue',
      'app/pages/settings/projects/[id]/labels.vue',
      'app/components/WorkflowTemplateEditor.vue',
      'app/components/WorkflowFlowPreview.vue',
      'app/components/TemplateMigrationModal.vue'
    ]
    for (const file of files) {
      const src = readSource(file)
      expect(src, file).not.toMatch(/\bfetch\s*\(/)
      expect(src, file).not.toMatch(/\brounded-(xl|2xl)\b/)
    }
  })
})
