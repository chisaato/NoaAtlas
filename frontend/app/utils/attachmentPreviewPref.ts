import { readStorageString, writeStorageString } from './storage'

export type AttachmentPreviewMode = 'drawer' | 'modal'

export const ATTACHMENT_PREVIEW_MODE_STORAGE_KEY = 'noa-atlas:attachment-preview-mode'
export const DEFAULT_ATTACHMENT_PREVIEW_MODE: AttachmentPreviewMode = 'drawer'

export const ATTACHMENT_PREVIEW_MODE_OPTIONS: Array<{ value: AttachmentPreviewMode; label: string; description: string }> = [
  { value: 'drawer', label: '右侧大面板（推荐）', description: '宽敞的右侧面板，保留任务上下文，适合阅读长文档。' },
  { value: 'modal', label: '居中弹窗', description: '居中浮层，聚焦单个文件。' }
]

export function isAttachmentPreviewMode(value: unknown): value is AttachmentPreviewMode {
  return value === 'drawer' || value === 'modal'
}

export function readAttachmentPreviewMode(): AttachmentPreviewMode {
  const raw = readStorageString(ATTACHMENT_PREVIEW_MODE_STORAGE_KEY)
  return isAttachmentPreviewMode(raw) ? raw : DEFAULT_ATTACHMENT_PREVIEW_MODE
}

export function writeAttachmentPreviewMode(mode: AttachmentPreviewMode): void {
  writeStorageString(ATTACHMENT_PREVIEW_MODE_STORAGE_KEY, mode)
}
