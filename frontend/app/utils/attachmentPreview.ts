export type AttachmentKind = 'markdown' | 'json' | 'text' | 'image' | 'pdf' | 'zip' | 'other'

export interface AttachmentPreviewTarget {
  url: string
  fileName: string
  contentType?: string | null
  sizeBytes?: number | null
  isImage?: boolean
}

const EXT_KIND: Record<string, AttachmentKind> = {
  md: 'markdown',
  markdown: 'markdown',
  json: 'json',
  txt: 'text',
  png: 'image',
  jpg: 'image',
  jpeg: 'image',
  webp: 'image',
  gif: 'image',
  pdf: 'pdf',
  zip: 'zip'
}

export function classifyAttachment(fileName: string, contentType?: string | null): AttachmentKind {
  const type = (contentType ?? '').toLowerCase()
  if (type === 'text/markdown') return 'markdown'
  if (type === 'application/json') return 'json'
  if (type === 'text/plain') return 'text'
  if (type.startsWith('image/')) return 'image'
  if (type === 'application/pdf') return 'pdf'
  if (type === 'application/zip') return 'zip'
  const ext = fileName.includes('.') ? fileName.split('.').pop()!.toLowerCase() : ''
  return EXT_KIND[ext] ?? 'other'
}

export function isPreviewableKind(kind: AttachmentKind): boolean {
  return kind === 'markdown' || kind === 'json' || kind === 'text' || kind === 'image'
}

export const ATTACHMENT_KIND_META: Record<AttachmentKind, { label: string; icon: string; colorClass: string }> = {
  markdown: { label: 'Markdown', icon: 'i-lucide-file-text', colorClass: 'text-info' },
  json: { label: 'JSON', icon: 'i-lucide-file-json', colorClass: 'text-warning' },
  text: { label: '文本', icon: 'i-lucide-file-type', colorClass: 'text-muted' },
  image: { label: '图片', icon: 'i-lucide-image', colorClass: 'text-success' },
  pdf: { label: 'PDF', icon: 'i-lucide-file-badge', colorClass: 'text-error' },
  zip: { label: '压缩包', icon: 'i-lucide-file-archive', colorClass: 'text-primary' },
  other: { label: '文件', icon: 'i-lucide-file', colorClass: 'text-muted' }
}

export function formatFileSize(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) return '—'
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(bytes < 10 * 1024 ? 1 : 0)} KB`
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  return `${(bytes / 1024 / 1024 / 1024).toFixed(1)} GB`
}

// JSON 美化；非法 JSON 原样返回，避免预览失败
export function prettyJson(source: string): string {
  try {
    return JSON.stringify(JSON.parse(source), null, 2)
  } catch {
    return source
  }
}

// 预览面板形态类名：移动端（< md）统一全屏贴边零留白，桌面端按形态区分
export const PREVIEW_MOBILE_FULLSCREEN_CLASS = 'inset-0 w-screen h-dvh max-w-none rounded-none border-0'

export function previewPanelClass(mode: 'drawer' | 'modal', wide: boolean): string {
  if (mode === 'drawer') {
    const width = wide ? 'md:w-[86vw]' : 'md:w-[min(860px,78vw)]'
    return `${PREVIEW_MOBILE_FULLSCREEN_CLASS} md:inset-y-0 md:left-auto md:right-0 md:h-dvh ${width} md:border-l md:border-default`
  }
  return `${PREVIEW_MOBILE_FULLSCREEN_CLASS} md:inset-auto md:left-1/2 md:top-1/2 md:-translate-x-1/2 md:-translate-y-1/2 md:w-[min(960px,86vw)] md:h-[min(82dvh,840px)] md:rounded-lg md:border md:border-default`
}
