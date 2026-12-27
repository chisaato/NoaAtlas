import type { LabelSetItem, TaskLabelItem } from '../types/atlas'
import type { AtlasTransport } from './transport'

export function createLabelsApi(transport: AtlasTransport) {
  const { request } = transport

  return {
    // --- 标签集模板（Workspace 唯一可编辑定义处） ---
    listLabelSets: () => request<LabelSetItem[]>('/api/label-sets'),
    createLabelSet: (payload: { name: string; description?: string | null }) =>
      request<LabelSetItem>('/api/label-sets', {
        method: 'POST',
        body: JSON.stringify({
          name: payload.name,
          description: payload.description ?? null
        })
      }),
    cloneLabelSet: (id: string, payload?: { name?: string | null; description?: string | null }) =>
      request<LabelSetItem>(`/api/label-sets/${encodeURIComponent(id)}/clone`, {
        method: 'POST',
        body: JSON.stringify({
          name: payload?.name ?? null,
          description: payload?.description ?? null
        })
      }),
    updateLabelSet: (
      id: string,
      payload: { name?: string | null; description?: string | null; clearDescription?: boolean }
    ) =>
      request<LabelSetItem>(`/api/label-sets/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify({
          ...payload,
          clearDescription: payload.clearDescription ?? false
        })
      }),
    deleteLabelSet: (id: string) =>
      request<void>(`/api/label-sets/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),
    setDefaultLabelSet: (id: string) =>
      request<LabelSetItem>(`/api/label-sets/${encodeURIComponent(id)}/set-default`, {
        method: 'POST'
      }),

    // --- 标签 CRUD（归属标签集模板，禁止项目私建） ---
    listLabels: (params?: string | { projectId?: string; labelSetId?: string }) => {
      const qs = new URLSearchParams()
      if (typeof params === 'string') {
        if (params) qs.set('projectId', params)
      } else if (params) {
        if (params.projectId) qs.set('projectId', params.projectId)
        if (params.labelSetId) qs.set('labelSetId', params.labelSetId)
      }
      const query = qs.toString()
      return request<TaskLabelItem[]>(`/api/labels${query ? `?${query}` : ''}`)
    },
    createLabel: (payload: {
      labelSetId?: string | null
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
          labelSetId: payload.labelSetId ?? null,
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
