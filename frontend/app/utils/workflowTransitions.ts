import type {
  LabelSetItem,
  ProjectItem,
  ProjectLabelSetMigrationPreview,
  ProjectWorkflowMigrationPreview,
  WorkflowItem,
  WorkflowStateItem,
  WorkflowTransitionItem
} from '../types/atlas'

export interface WorkflowTransitionSource {
  strictTransitions?: boolean
  states: WorkflowStateItem[]
  transitions?: WorkflowTransitionItem[] | null
}

/**
 * 构建按源状态 ID 索引的允许目标状态集合（邻接表）。
 */
export function buildWorkflowTransitionMatrix(
  workflow: Pick<WorkflowTransitionSource, 'states' | 'transitions'> | null | undefined
): Map<string, Set<string>> {
  const matrix = new Map<string, Set<string>>()
  if (!workflow) return matrix
  for (const state of workflow.states) {
    matrix.set(state.id, new Set<string>())
  }
  for (const edge of workflow.transitions ?? []) {
    if (edge.fromStateId === edge.toStateId) continue
    const set = matrix.get(edge.fromStateId)
    if (set) {
      set.add(edge.toStateId)
    } else {
      matrix.set(edge.fromStateId, new Set([edge.toStateId]))
    }
  }
  return matrix
}

/**
 * 判断工作流中是否允许从 fromStateId 流转到 toStateId。
 * 宽松模式下允许任意状态互转；严格模式下必须命中已配置的流转边（或保持当前状态不变）。
 */
export function canTransitionState(
  workflow: WorkflowTransitionSource | null | undefined,
  fromStateId: string,
  toStateId: string
): boolean {
  if (!workflow || !fromStateId || !toStateId) return true
  if (fromStateId === toStateId) return true
  if (!workflow.strictTransitions) return true
  const transitions = workflow.transitions ?? []
  return transitions.some(t => t.fromStateId === fromStateId && t.toStateId === toStateId)
}

/**
 * 返回任务在当前状态下可选的目标状态列表：
 * - 宽松模式：全部状态；
 * - 严格模式：当前状态自身 + 所有存在 (currentStateId -> target) 边的合法目标状态。
 */
export function getAllowedTargetStates(
  workflow: WorkflowTransitionSource | null | undefined,
  currentStateId: string
): WorkflowStateItem[] {
  if (!workflow) return []
  const ordered = workflow.states.slice().sort((a, b) => a.sortOrder - b.sortOrder)
  if (!workflow.strictTransitions || !currentStateId) {
    return ordered
  }
  const allowedIds = new Set<string>([currentStateId])
  for (const edge of workflow.transitions ?? []) {
    if (edge.fromStateId === currentStateId) {
      allowedIds.add(edge.toStateId)
    }
  }
  return ordered.filter(s => allowedIds.has(s.id))
}

/**
 * 生成严格模式非法拖拽时的友好中文提示文案。
 */
export function formatStrictTransitionHint(
  workflow: WorkflowTransitionSource | null | undefined,
  fromStateId: string,
  targetStateName?: string
): string {
  const allowed = getAllowedTargetStates(workflow, fromStateId).filter(s => s.id !== fromStateId)
  const targetDesc = targetStateName ? `「${targetStateName}」` : '目标状态'
  if (allowed.length === 0) {
    return `当前工作流为严格流转模式，不可直接流转至${targetDesc}（当前状态无可流转的目标状态）。`
  }
  return `严格流转模式不允许直接流转至${targetDesc}，仅允许流转至：${allowed.map(s => `「${s.name}」`).join('、')}。`
}

export function buildInitialStateMappings(
  preview: ProjectWorkflowMigrationPreview
): Record<string, string> {
  const fallbackTarget = preview.targetStates.find(s => s.isDefault)?.id ?? preview.targetStates[0]?.id ?? ''
  const result: Record<string, string> = {}
  for (const item of preview.items) {
    result[item.oldStateId] = item.suggestedTargetStateId || fallbackTarget
  }
  return result
}

export function areAllStateMappingsValid(
  preview: ProjectWorkflowMigrationPreview,
  mappings: Record<string, string>
): boolean {
  const validTargets = new Set(preview.targetStates.map(s => s.id))
  return preview.items.every(item => {
    const target = mappings[item.oldStateId]
    return Boolean(target && validTargets.has(target))
  })
}

export function buildInitialLabelMappings(
  preview: ProjectLabelSetMigrationPreview
): Record<string, string | null> {
  const result: Record<string, string | null> = {}
  for (const item of preview.items) {
    result[item.oldLabelId] = item.suggestedTargetLabelId ?? null
  }
  return result
}

export function resolveFullWorkflowForProject(
  projectWorkflowId: string | null | undefined,
  workflows: WorkflowItem[]
): WorkflowItem | null {
  if (!projectWorkflowId) return null
  return workflows.find(w => w.id === projectWorkflowId) ?? null
}

/**
 * 解析项目切换为「继承父项目 / 工作区默认」时将要生效的工作流模板（用于切回继承时的实时只读预览）。
 */
export function resolveInheritedWorkflow(
  project: Pick<ProjectItem, 'parentId' | 'isImplicit'> | null | undefined,
  projects: readonly Pick<ProjectItem, 'id' | 'effectiveWorkflowId' | 'effectiveWorkflow'>[],
  workflows: readonly WorkflowItem[]
): WorkflowItem | null {
  if (!project) return workflows.find(w => w.isWorkspaceDefault) ?? workflows[0] ?? null
  if (project.parentId) {
    const parent = projects.find(p => p.id === project.parentId)
    const parentWfId = parent?.effectiveWorkflowId ?? parent?.effectiveWorkflow?.id
    if (parentWfId) {
      const matched = workflows.find(w => w.id === parentWfId)
      if (matched) return matched
    }
  }
  if (project.isImplicit) {
    return workflows.find(w => w.key === 'todo')
      ?? workflows.find(w => w.isWorkspaceDefault)
      ?? workflows[0]
      ?? null
  }
  return workflows.find(w => w.isWorkspaceDefault)
    ?? workflows.find(w => w.key === 'simple')
    ?? workflows[0]
    ?? null
}

/**
 * 解析项目切换为「继承父项目 / 工作区默认」时将要生效的标签集模板（用于切回继承时的实时只读预览）。
 */
export function resolveInheritedLabelSet(
  project: Pick<ProjectItem, 'parentId'> | null | undefined,
  projects: readonly Pick<ProjectItem, 'id' | 'effectiveLabelSetId'>[],
  labelSets: readonly LabelSetItem[]
): LabelSetItem | null {
  if (project?.parentId) {
    const parent = projects.find(p => p.id === project.parentId)
    if (parent?.effectiveLabelSetId) {
      const matched = labelSets.find(s => s.id === parent.effectiveLabelSetId)
      if (matched) return matched
    }
  }
  return labelSets.find(s => s.isDefault) ?? labelSets[0] ?? null
}
