import type { TaskLabelItem } from '../types/atlas'
import type { AtlasTransport } from './transport'

export function createLabelsApi(transport: AtlasTransport) {
  const { request } = transport

  return {
    listLabels: (projectId?: string) => {
      const qs = new URLSearchParams()
      if (projectId) qs.set('projectId', projectId)
      const query = qs.toString()
      return request<TaskLabelItem[]>(`/api/labels${query ? `?${query}` : ''}`)
    },
    createLabel: (payload: {
      projectId?: string | null
      name: string
      color?: string | null
      description?: string | null
      groupKey?: string | null
      groupName?: string | null
      sortOrder?: number
    }) =>
      request<TaskLabelItem>('/api/labels', {
        method: 'POST',
        body: JSON.stringify({
          projectId: payload.projectId ?? null,
          name: payload.name,
          color: payload.color ?? '#64748b',
          description: payload.description ?? null,
          groupKey: payload.groupKey ?? null,
          groupName: payload.groupName ?? null,
          sortOrder: payload.sortOrder ?? 50
        })
      }),
    updateLabel: (
      id: string,
      payload: {
        name?: string | null
        color?: string | null
        description?: string | null
        clearDescription?: boolean
        groupKey?: string | null
        groupName?: string | null
        clearGroup?: boolean
        sortOrder?: number
      }
    ) =>
      request<TaskLabelItem>(`/api/labels/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify({
          ...payload,
          clearDescription: payload.clearDescription ?? false,
          clearGroup: payload.clearGroup ?? false
        })
      }),
    deleteLabel: (id: string) =>
      request<void>(`/api/labels/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      })
  }
}
