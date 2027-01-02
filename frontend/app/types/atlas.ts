import type { components } from './api.gen'

type Schemas = components['schemas']

export type PrincipalType = Schemas['PrincipalType']
export type PrincipalKind = Schemas['PrincipalKind']
export type ProjectVisibility = Schemas['ProjectVisibility']
export type AclRole = Schemas['AclRole']
export type WorkspaceRole = Schemas['WorkspaceRole']
export type SignupPolicy = Schemas['SignupPolicy']
export type StateCategory = Schemas['StateCategory']
export type TaskResolution = Schemas['TaskResolution']
export type TaskPriority = Schemas['TaskPriority']
export type TaskLinkType = Schemas['TaskLinkType']
export type TaskLinkSemantics = Schemas['TaskLinkSemantics']
export type TaskLinkDirection = Schemas['TaskLinkDirection']
// 与后端 Noa.Atlas.Abstractions.Domain.Enums.ViewDisplayType 逐项对齐
export type ViewDisplayType = Schemas['ViewDisplayType']

export type PrincipalContext = Schemas['PrincipalContext']

// 后端 AuthUserDto 暂未暴露 avatarUrl/isDisabled，前端保留可选/兼容字段以平滑衔接既有会话与单测
export type AuthUserInfo = Schemas['AuthUserDto'] & {
  avatarUrl?: string | null
  isDisabled?: boolean
}

export type AuthSessionResponse = Omit<Schemas['AuthSessionResponse'], 'user'> & {
  user: AuthUserInfo
}

export type CompleteSetupRequest = Schemas['CompleteSetupRequest']
export type UpdateMyProfileRequest = Schemas['UpdateMyProfileRequest']
export type StarMapMode = 'focus' | 'overview'
export type StarMapSnapshotStatus = Schemas['StarMapSnapshotStatus']
export type StarMapSnapshotStatusResponse = Schemas['StarMapSnapshotStatusResponse']
export type StarMapOverviewRefreshRequest = Schemas['StarMapOverviewRefreshRequest']

// 后端 OidcProviderSummaryDto 仅返回 key/displayName，此处兼容既有 UI 读取的可选策略字段
export type OidcProviderPublicInfo = Schemas['OidcProviderSummaryDto'] & {
  allowCreateUser?: boolean
  requireInvite?: boolean
}

export type PublicAuthConfig = Omit<Schemas['AuthConfigResponse'], 'oidcProviders'> & {
  oidcProviders: OidcProviderPublicInfo[]
}

export type ActiveSessionItem = Schemas['ActiveSessionDto']
export type ExternalIdentityItem = Schemas['ExternalIdentityItemDto']

// 基于后端宽 DTO 派生判别联合，保留 outcome 收窄能力
type OidcExchangeBase = Schemas['OidcExchangeResponse']

export interface OidcExchangeSessionResult {
  outcome: 'session'
  accessToken: NonNullable<OidcExchangeBase['accessToken']>
  accessExpiresAt: NonNullable<OidcExchangeBase['accessExpiresAt']>
  refreshToken: NonNullable<OidcExchangeBase['refreshToken']>
  refreshExpiresAt: NonNullable<OidcExchangeBase['refreshExpiresAt']>
  user: AuthUserInfo
}

export interface OidcExchangeLinkedResult {
  outcome: 'linked'
  providerKey: NonNullable<OidcExchangeBase['providerKey']>
  returnUrl: NonNullable<OidcExchangeBase['returnUrl']>
}

export interface OidcExchangePendingLinkResult {
  outcome: 'pending_link'
  ticket: NonNullable<OidcExchangeBase['ticket']>
  providerKey: NonNullable<OidcExchangeBase['providerKey']>
  providerDisplayName: NonNullable<OidcExchangeBase['providerDisplayName']>
  issuer: NonNullable<OidcExchangeBase['issuer']>
  subject: NonNullable<OidcExchangeBase['subject']>
  email?: OidcExchangeBase['email']
  displayName?: OidcExchangeBase['displayName']
  avatarUrl?: OidcExchangeBase['avatarUrl']
  canCreateUser: NonNullable<OidcExchangeBase['canCreateUser']>
  createUserBlockedReason?: OidcExchangeBase['createUserBlockedReason']
  requireInvite: NonNullable<OidcExchangeBase['requireInvite']>
  expiresAt: NonNullable<OidcExchangeBase['expiresAt']>
}

export type OidcExchangeResult =
  | OidcExchangeSessionResult
  | OidcExchangeLinkedResult
  | OidcExchangePendingLinkResult

export type AdminProviderPolicy = Schemas['OidcProviderPolicy']
export type AdminSettingsResponse = Schemas['AdminSettingsResponse']
export type AdminUserItem = Schemas['AdminUserListItemResponse']
export type InviteCodeItem = Schemas['AdminInviteItemResponse']
export type ApiTokenItem = Schemas['ApiTokenItemResponse']
export type PrincipalItem = Schemas['PrincipalItemResponse']
export type PrincipalLookupItem = Schemas['PrincipalLookupResponse']
export type WorkflowStateItem = Schemas['WorkflowStateResponse']
export type WorkflowTransitionItem = Schemas['WorkflowTransitionResponse']
export type WorkflowStateInput = Schemas['WorkflowStateInput']
export type WorkflowTransitionInput = Schemas['WorkflowTransitionInput']
export type WorkflowStateInUseItem = Schemas['WorkflowStateInUseItem']
export type WorkflowStateInUseConflict = Schemas['WorkflowStateInUseConflictResponse']
export type WorkflowItem = Schemas['WorkflowResponse']
export type ProjectItem = Schemas['ProjectResponse']
export type StarredProjectItem = Schemas['StarredProjectItemResponse']
export type ProjectStarStatus = Schemas['ProjectStarStatusResponse']
export type ProjectAclItem = Schemas['ProjectAclItemResponse']
export type ProjectAclUpsertResult = Schemas['ProjectAclUpsertResponse']
export type ProjectWorkflowMigrationPreview = Schemas['ProjectWorkflowMigrationPreviewResponse']
export type WorkflowStateMigrationItem = Schemas['WorkflowStateMigrationPreviewItem']
export type ProjectLabelSetMigrationPreview = Schemas['ProjectLabelSetMigrationPreviewResponse']
export type LabelMigrationItem = Schemas['LabelMigrationPreviewItem']
export type TaskItem = Schemas['TaskListItemResponse']
export type TaskSuggestItem = Schemas['TaskSuggestItemResponse']
export type TaskListPage = Schemas['TaskListPageResponse']
export type TaskLabelBadge = Schemas['TaskLabelBadgeDto']
export type TaskLabelItem = Schemas['TaskLabelResponse']
export type LabelSetItem = Schemas['LabelSetResponse']
export type TaskActivityItem = Schemas['TaskActivityResponse']
export type TaskActivityPage = Schemas['TaskActivityPageResponse']
export type TaskDetail = Schemas['TaskDetailResponse']
export type TaskServerSortBy = 'updatedAt' | 'createdAt' | 'number'
export type TaskServerSortDir = 'desc' | 'asc'
export type TaskLinkDetail = Schemas['TaskLinkDetailResponse']
export type TaskLinkTypeItem = Schemas['TaskLinkTypeResponse']
export type TaskLinkTypeTemplate = Schemas['TaskLinkTypeTemplateResponse']
export type TaskLinkTypeTemplateEntry = Schemas['TaskLinkTypeTemplateEntryResponse']
export type StarMapNode = Schemas['StarMapNodeResponse']

export interface StarMapEdge extends Omit<Schemas['StarMapEdgeResponse'], 'kind'> {
  kind: 'Blocks' | 'Directed' | 'RelatesTo' | 'Duplicates' | 'ParentChild'
}

export interface StarMapGraph extends Omit<Schemas['StarMapConstellationResponse'], 'edges' | 'snapshotStatus'> {
  edges: StarMapEdge[]
  snapshotStatus?: StarMapSnapshotStatus | null
}

function normalizeSnapshotStatus(raw: unknown): StarMapSnapshotStatus | null {
  return raw === 'Queued' || raw === 'Running' || raw === 'Ready' || raw === 'Failed' ? raw : null
}

export function createEmptyStarMapGraph(): StarMapGraph {
  return {
    nodes: [],
    edges: [],
    totalNodeCount: 0,
    truncated: false,
    omittedClosedCount: 0,
    appliedMaxNodes: 150,
    mode: 'overview',
    isCached: false,
    cachedAt: null,
    windowDays: 30,
    maxFanoutPerNode: 12,
    omittedFanoutCount: 0,
    snapshotStatus: null,
    snapshotRequestedAt: null,
    snapshotStartedAt: null,
    snapshotCompletedAt: null,
    snapshotError: null
  }
}

export function normalizeStarMapGraph(raw: Partial<StarMapGraph> | null | undefined): StarMapGraph {
  const nodes = Array.isArray(raw?.nodes) ? raw.nodes : []
  const edges = Array.isArray(raw?.edges) ? raw.edges : []
  return {
    nodes,
    edges,
    totalNodeCount: typeof raw?.totalNodeCount === 'number' ? raw.totalNodeCount : nodes.length,
    truncated: Boolean(raw?.truncated),
    omittedClosedCount: typeof raw?.omittedClosedCount === 'number' ? raw.omittedClosedCount : 0,
    appliedMaxNodes: typeof raw?.appliedMaxNodes === 'number' ? raw.appliedMaxNodes : 150,
    mode: raw?.mode === 'focus' ? 'focus' : 'overview',
    isCached: Boolean(raw?.isCached),
    cachedAt: raw?.cachedAt ?? null,
    windowDays: typeof raw?.windowDays === 'number' ? raw.windowDays : 30,
    maxFanoutPerNode: typeof raw?.maxFanoutPerNode === 'number' ? raw.maxFanoutPerNode : 12,
    omittedFanoutCount: typeof raw?.omittedFanoutCount === 'number' ? raw.omittedFanoutCount : 0,
    snapshotStatus: normalizeSnapshotStatus(raw?.snapshotStatus),
    snapshotRequestedAt: raw?.snapshotRequestedAt ?? null,
    snapshotStartedAt: raw?.snapshotStartedAt ?? null,
    snapshotCompletedAt: raw?.snapshotCompletedAt ?? null,
    snapshotError: raw?.snapshotError ?? null
  }
}

export type CycleItem = Schemas['CycleResponse']

export interface CliAuthRequestInfo extends Omit<Schemas['CliAuthRequestInfoDto'], 'mode'> {
  mode: 'callback' | 'manual'
}

export interface CliAuthApproveResponse extends Omit<Schemas['CliAuthApproveResponseDto'], 'mode'> {
  mode: 'callback' | 'manual'
}

export type SavedViewItem = Schemas['SavedViewResponse']
export type AttachmentItem = Schemas['AttachmentResponse']
export type WorkspaceItem = Schemas['WorkspaceResponse']
export type WorkspaceMemberItem = Schemas['WorkspaceMemberResponse']

export type PermissionScope = Schemas['PermissionScope']
export type PermissionRiskLevel = Schemas['PermissionRiskLevel']
export type PermissionSubjectType = Schemas['PermissionSubjectType']
export type PermissionEffect = Schemas['PermissionEffect']
export type PermissionDecisionSource = Schemas['PermissionDecisionSource']
export type PermissionDefinitionItem = Schemas['PermissionDefinitionResponse']
export type PermissionCatalog = Schemas['PermissionCatalogResponse']
export type PermissionSchemeRuleItem = Schemas['PermissionSchemeRuleResponse']
export type PermissionSchemeRuleInput = Schemas['PermissionSchemeRuleInput']
export type PermissionSchemeItem = Schemas['PermissionSchemeResponse']
export type WorkspaceGroupMemberItem = Schemas['WorkspaceGroupMemberResponse']
export type WorkspaceGroupItem = Schemas['WorkspaceGroupResponse']
export type ProjectPermissionSchemeBinding = Schemas['ProjectPermissionSchemeBindingResponse']
export type ProjectPermissionOverrideItem = Schemas['ProjectPermissionOverrideItemResponse']
export type ProjectPermissionOverrideInput = Schemas['ProjectPermissionOverrideInput']
export type ProjectPermissionExplainItem = Schemas['ProjectPermissionExplainItemResponse']
export type ProjectPermissionExplain = Schemas['ProjectPermissionExplainResponse']
export type AuthzAuditEventItem = Schemas['AuthzAuditEventResponse']

export const PROJECT_WORKFLOW_INHERIT_VALUE = '__AUTO__' as const
export const PROJECT_LABEL_SET_INHERIT_VALUE = '__AUTO__' as const
export const PROJECT_PERMISSION_SCHEME_INHERIT_VALUE = '__AUTO__' as const
export const PROJECT_PARENT_ROOT_VALUE = '__ROOT__' as const

export const PROJECT_VISIBILITY_META: Record<ProjectVisibility, { label: string; shortLabel: string; desc: string; color: 'neutral' | 'info' | 'primary' }> = {
  Private: {
    label: '仅自己可见 (Private)',
    shortLabel: '仅自己可见',
    desc: '仅项目所有者本人可见（既有 ACL 不生效）；添加 ACL 授权后会自动切换为「按授权树共享」。',
    color: 'neutral'
  },
  Shared: {
    label: '按授权树共享 (Shared)',
    shortLabel: '授权树共享',
    desc: '项目所有者与命中授权树的成员可访问，授权会沿子项目向下继承。',
    color: 'info'
  },
  Workspace: {
    label: '工作区成员可见 (Workspace)',
    shortLabel: '工作区可见',
    desc: '工作区正式成员（Owner / Admin / Member）默认可见；访客（Guest）默认无权，需显式授权。',
    color: 'primary'
  }
}

export const PROJECT_VISIBILITY_OPTIONS: Array<{ label: string; value: ProjectVisibility }> = [
  { label: PROJECT_VISIBILITY_META.Private.label, value: 'Private' },
  { label: PROJECT_VISIBILITY_META.Shared.label, value: 'Shared' },
  { label: PROJECT_VISIBILITY_META.Workspace.label, value: 'Workspace' }
]

export const ACL_ROLE_LABELS: Record<AclRole, string> = {
  Viewer: '只读',
  Member: '协作',
  Admin: '管理'
}

export const ACL_ROLE_OPTIONS: Array<{ label: string; value: AclRole }> = [
  { label: ACL_ROLE_LABELS.Viewer, value: 'Viewer' },
  { label: ACL_ROLE_LABELS.Member, value: 'Member' },
  { label: ACL_ROLE_LABELS.Admin, value: 'Admin' }
]

export const WORKSPACE_ROLE_META: Record<WorkspaceRole, { label: string; color: 'primary' | 'warning' | 'info' | 'neutral' }> = {
  Owner: { label: '所有者', color: 'primary' },
  Admin: { label: '管理员', color: 'warning' },
  Member: { label: '成员', color: 'info' },
  Guest: { label: '访客', color: 'neutral' }
}

export const CATEGORY_META: Record<StateCategory, { label: string; color: 'info' | 'warning' | 'success'; icon: string }> = {
  Open: { label: '待处理', color: 'info', icon: 'i-lucide-circle' },
  Active: { label: '进行中', color: 'warning', icon: 'i-lucide-timer' },
  Closed: { label: '已结束', color: 'success', icon: 'i-lucide-check-circle-2' }
}

export const PRIORITY_META: Record<TaskPriority, { label: string; color: 'neutral' | 'info' | 'warning' | 'error'; icon: string; rank: number }> = {
  Urgent: { label: '紧急', color: 'error', icon: 'i-lucide-flame', rank: 4 },
  High: { label: '高', color: 'warning', icon: 'i-lucide-arrow-up', rank: 3 },
  Medium: { label: '中', color: 'info', icon: 'i-lucide-minus', rank: 2 },
  Low: { label: '低', color: 'neutral', icon: 'i-lucide-arrow-down', rank: 1 },
  None: { label: '无', color: 'neutral', icon: 'i-lucide-dot', rank: 0 }
}

export const RESOLUTION_META: Record<TaskResolution, { label: string }> = {
  None: { label: '未完结' },
  Completed: { label: '已完成' },
  Canceled: { label: '已取消' },
  NotPlanned: { label: '暂不计划' },
  Duplicate: { label: '重复任务' }
}

export const LABEL_COLOR_PRESETS = [
  '#6366f1',
  '#3b82f6',
  '#0ea5e9',
  '#10b981',
  '#f59e0b',
  '#ef4444',
  '#ec4899',
  '#8b5cf6',
  '#64748b'
] as const

// 生成任务详情 URL 段：优先使用短 ID（如 ATLAS-1），无前缀任务退化为全局数字（如 6，避免 # 成为 URL hash）
export function getTaskRouteKey(target: {
  id: string
  shortKey?: string | null
  displayKey?: string | null
  number?: number
}): string {
  if (target.shortKey && target.shortKey.trim()) {
    return target.shortKey.trim()
  }
  if (typeof target.number === 'number' && Number.isFinite(target.number)) {
    return String(target.number)
  }
  if (target.displayKey && target.displayKey.trim()) {
    return target.displayKey.trim().replace(/^#/, '')
  }
  return target.id
}

export function normalizeTaskRouteParam(idOrKey: string): string {
  return idOrKey.trim().replace(/^#/, '')
}
