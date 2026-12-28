import type {
  StarMapGraph,
  StarMapMode,
  StarMapOverviewRefreshRequest,
  StarMapSnapshotStatusResponse,
  TaskLinkDirection,
  TaskLinkSemantics,
  TaskLinkType,
  TaskLinkTypeItem,
  TaskLinkTypeTemplate
} from '../types/atlas'
import type { AtlasTransport } from './transport'

export interface StarMapParams {
  projectId?: string
  cycleId?: string
  rootTask?: string
  includeClosed?: boolean
  maxNodes?: number
  maxDepth?: number
  mode?: StarMapMode
  maxFanoutPerNode?: number
  windowDays?: number
  forceRefresh?: boolean
}

export function buildStarMapQuery(params?: StarMapParams): string {
  const qs = new URLSearchParams()
  if (params?.projectId) qs.set('projectId', params.projectId)
  if (params?.cycleId) qs.set('cycleId', params.cycleId)
  if (params?.rootTask) qs.set('rootTask', params.rootTask)
  if (params?.includeClosed !== undefined) qs.set('includeClosed', String(params.includeClosed))
  if (params?.maxNodes !== undefined) qs.set('maxNodes', String(params.maxNodes))
  if (params?.maxDepth !== undefined) qs.set('maxDepth', String(params.maxDepth))
  if (params?.mode) qs.set('mode', params.mode)
  if (params?.maxFanoutPerNode !== undefined) qs.set('maxFanoutPerNode', String(params.maxFanoutPerNode))
  if (params?.windowDays !== undefined) qs.set('windowDays', String(params.windowDays))
  if (params?.forceRefresh) qs.set('forceRefresh', 'true')
  return qs.toString()
}

export function createStarMapApi(transport: AtlasTransport) {
  const { request } = transport

  return {
    listLinkTypes: (includeDisabled = false) =>
      request<TaskLinkTypeItem[]>(`/api/link-types${includeDisabled ? '?includeDisabled=true' : ''}`),

    listAdminLinkTypeTemplates: () =>
      request<TaskLinkTypeTemplate[]>('/api/admin/link-types/templates'),

    applyAdminLinkTypeTemplate: (payload: { templateKey: string; disableOthers?: boolean }) =>
      request<TaskLinkTypeItem[]>('/api/admin/link-types/apply-template', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),

    createAdminLinkType: (payload: {
      key: string
      name: string
      outwardLabel: string
      inwardLabel: string
      semantics: TaskLinkSemantics
      enforceAcyclic?: boolean
      color?: string
      sortOrder?: number
      isEnabled?: boolean
    }) =>
      request<TaskLinkTypeItem>('/api/admin/link-types', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),

    updateAdminLinkType: (
      id: string,
      payload: {
        name?: string
        outwardLabel?: string
        inwardLabel?: string
        semantics?: TaskLinkSemantics
        enforceAcyclic?: boolean
        color?: string
        sortOrder?: number
        isEnabled?: boolean
      }
    ) =>
      request<TaskLinkTypeItem>(`/api/admin/link-types/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),

    deleteAdminLinkType: (id: string) =>
      request<void>(`/api/admin/link-types/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),

    addLink: (
      sourceIdOrKey: string,
      targetIdOrKey: string,
      options:
        | TaskLinkType
        | { linkTypeKey?: string; linkType?: TaskLinkType; direction?: TaskLinkDirection }
    ) => {
      const body = typeof options === 'string'
        ? { targetIdOrKey, linkType: options }
        : {
            targetIdOrKey,
            linkTypeKey: options.linkTypeKey,
            linkType: options.linkType,
            direction: options.direction ?? 'Outward'
          }
      return request<void>(`/api/tasks/${encodeURIComponent(sourceIdOrKey)}/links`, {
        method: 'POST',
        body: JSON.stringify(body)
      })
    },

    removeLink: (
      sourceIdOrKey: string,
      targetIdOrKey: string,
      options:
        | TaskLinkType
        | { linkTypeKey?: string; linkType?: TaskLinkType; direction?: TaskLinkDirection }
    ) => {
      const qs = new URLSearchParams({ targetIdOrKey })
      if (typeof options === 'string') {
        qs.set('linkType', options)
      } else {
        if (options.linkTypeKey) qs.set('linkTypeKey', options.linkTypeKey)
        if (options.linkType) qs.set('linkType', options.linkType)
        if (options.direction) qs.set('direction', options.direction)
      }
      return request<void>(
        `/api/tasks/${encodeURIComponent(sourceIdOrKey)}/links?${qs.toString()}`,
        { method: 'DELETE' }
      )
    },

    getStarMap: (params?: StarMapParams) => {
      const q = buildStarMapQuery(params)
      return request<StarMapGraph>(`/api/starmap${q ? `?${q}` : ''}`)
    },

    refreshStarMapOverview: (payload: StarMapOverviewRefreshRequest) =>
      request<StarMapSnapshotStatusResponse>('/api/starmap/overview/refresh', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
  }
}
