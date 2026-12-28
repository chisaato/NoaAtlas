import { AtlasApiError } from '../utils/authClient'
import type { AttachmentItem } from '../types/atlas'
import type { AtlasTransport } from './transport'

export interface AttachmentContent {
  blob: Blob
  contentType: string
  fileName: string | null
}

const CONTENT_CACHE_TTL_MS = 60_000
const CONTENT_CACHE_MAX_ENTRIES = 16
const CONTENT_CACHE_MAX_BYTES = 5 * 1024 * 1024
const contentCache = new Map<string, { at: number; value: AttachmentContent }>()

// 解析 Content-Disposition 中的文件名（优先 RFC 5987 filename*）
export function parseContentDispositionFileName(header: string | null): string | null {
  if (!header) return null
  const star = /filename\*\s*=\s*(?:UTF-8|utf-8)''([^;]+)/.exec(header)
  if (star?.[1]) {
    try {
      return decodeURIComponent(star[1].trim())
    } catch {
      // 忽略非法编码，回退到普通 filename
    }
  }
  const plain = /filename\s*=\s*"?([^";]+)"?/.exec(header)
  return plain?.[1]?.trim() || null
}

function readContentCache(url: string): AttachmentContent | null {
  const hit = contentCache.get(url)
  if (!hit) return null
  if (Date.now() - hit.at > CONTENT_CACHE_TTL_MS) {
    contentCache.delete(url)
    return null
  }
  return hit.value
}

function writeContentCache(url: string, value: AttachmentContent) {
  if (value.blob.size > CONTENT_CACHE_MAX_BYTES) return
  if (contentCache.size >= CONTENT_CACHE_MAX_ENTRIES) {
    const oldest = contentCache.keys().next().value
    if (oldest !== undefined) contentCache.delete(oldest)
  }
  contentCache.set(url, { at: Date.now(), value })
}

export function clearAttachmentContentCache(url?: string) {
  if (url) contentCache.delete(url)
  else contentCache.clear()
}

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
    deleteAttachment: (id: string) => {
      clearAttachmentContentCache()
      return request<void>(`/api/attachments/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      })
    },
    // 鉴权读取附件原文（带内存短期缓存，避免预览重复下载）
    fetchAttachmentContent: async (url: string): Promise<AttachmentContent> => {
      const cached = readContentCache(url)
      if (cached) return cached
      const res = await client.authFetch(url)
      if (!res.ok) {
        throw new AtlasApiError(`附件加载失败 (${res.status})`, res.status, null)
      }
      const blob = await res.blob()
      const value: AttachmentContent = {
        blob,
        contentType: (res.headers.get('Content-Type') ?? blob.type ?? '').split(';')[0]?.trim() ?? '',
        fileName: parseContentDispositionFileName(res.headers.get('Content-Disposition'))
      }
      writeContentCache(url, value)
      return value
    },
    fetchAttachmentText: async (url: string): Promise<string> => {
      const cached = readContentCache(url)
      if (cached) return cached.blob.text()
      const res = await client.authFetch(url)
      if (!res.ok) {
        throw new AtlasApiError(`附件加载失败 (${res.status})`, res.status, null)
      }
      const blob = await res.blob()
      writeContentCache(url, {
        blob,
        contentType: (res.headers.get('Content-Type') ?? blob.type ?? '').split(';')[0]?.trim() ?? '',
        fileName: parseContentDispositionFileName(res.headers.get('Content-Disposition'))
      })
      return blob.text()
    },
    // 触发浏览器下载（鉴权拉取 Blob 后经临时 ObjectURL 保存）
    downloadAttachment: async (url: string, fileName: string): Promise<void> => {
      const res = await client.authFetch(url)
      if (!res.ok) {
        throw new AtlasApiError(`附件下载失败 (${res.status})`, res.status, null)
      }
      const objectUrl = URL.createObjectURL(await res.blob())
      try {
        const anchor = document.createElement('a')
        anchor.href = objectUrl
        anchor.download = fileName
        anchor.rel = 'noopener'
        document.body.appendChild(anchor)
        anchor.click()
        anchor.remove()
      } finally {
        setTimeout(() => URL.revokeObjectURL(objectUrl), 10_000)
      }
    },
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
