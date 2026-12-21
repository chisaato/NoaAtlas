import type {
  CreateIssuePayload,
  CreateProjectPayload,
  IssueItem,
  IssueStatus,
  ProjectItem,
  UpdateIssuePayload
} from '../types/issues'

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, {
    headers: {
      'Content-Type': 'application/json',
      ...(init?.headers ?? {})
    },
    ...init
  })

  if (!response.ok) {
    let message = `请求失败 (${response.status})`
    try {
      const body = await response.json() as { error?: string }
      if (body?.error) {
        message = body.error
      }
    } catch {
      // 忽略非 JSON 错误体
    }
    throw new Error(message)
  }

  if (response.status === 204) {
    return undefined as T
  }

  return response.json() as Promise<T>
}

export const apiClient = {
  listProjects: () => request<ProjectItem[]>('/api/projects'),

  createProject: (payload: CreateProjectPayload) =>
    request<ProjectItem>('/api/projects', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),

  listIssues: (params?: { projectKey?: string; status?: IssueStatus }) => {
    const search = new URLSearchParams()
    if (params?.projectKey) search.set('projectKey', params.projectKey)
    if (params?.status) search.set('status', params.status)
    const qs = search.toString()
    return request<IssueItem[]>(`/api/issues${qs ? `?${qs}` : ''}`)
  },

  createIssue: (payload: CreateIssuePayload) =>
    request<IssueItem>('/api/issues', {
      method: 'POST',
      body: JSON.stringify(payload)
    }),

  updateIssue: (id: string, payload: UpdateIssuePayload) =>
    request<IssueItem>(`/api/issues/${id}`, {
      method: 'PATCH',
      body: JSON.stringify(payload)
    }),

  deleteIssue: (id: string) =>
    request<void>(`/api/issues/${id}`, {
      method: 'DELETE'
    })
}
