import { AtlasApiError } from '../utils/authClient'
import type { AttachmentItem } from '../types/atlas'
import type { AtlasTransport } from './transport'

export function createAttachmentsApi(transport: AtlasTransport) {
  const { client, request } = transport

  return {
    uploadAttachment: (file: File, opts?: { projectId?: string; taskId?: string }) => {
      const form = new FormData()
      form.append('file', file)
      if (opts?.projectId) form.append('projectId', opts.projectId)
      if (opts?.taskId) form.append('taskId', opts.taskId)
      // 严禁手写 Content-Type，交由浏览器自动生成 multipart boundary
      return request<AttachmentItem>('/api/attachments', {
        method: 'POST',
        body: form
      })
    },
    listAttachments: (params?: { projectId?: string; taskId?: string }) => {
      const qs = new URLSearchParams()
      if (params?.projectId) qs.set('projectId', params.projectId)
      if (params?.taskId) qs.set('taskId', params.taskId)
      const query = qs.toString()
      return request<AttachmentItem[]>(`/api/attachments${query ? `?${query}` : ''}`)
    },
    deleteAttachment: (id: string) =>
      request<void>(`/api/attachments/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),
    fetchAttachmentBlobUrl: async (url: string): Promise<string> => {
      const res = await client.authFetch(url)
      if (!res.ok) {
        throw new AtlasApiError(`附件加载失败 (${res.status})`, res.status, null)
      }
      const blob = await res.blob()
      return URL.createObjectURL(blob)
    }
  }
}
