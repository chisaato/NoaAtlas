import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { beforeEach, describe, expect, it } from 'vitest'
import {
  classifyAttachment,
  formatFileSize,
  isPreviewableKind,
  prettyJson,
  previewPanelClass,
  PREVIEW_MOBILE_FULLSCREEN_CLASS
} from '../app/utils/attachmentPreview'
import {
  ATTACHMENT_PREVIEW_MODE_STORAGE_KEY,
  DEFAULT_ATTACHMENT_PREVIEW_MODE,
  readAttachmentPreviewMode,
  writeAttachmentPreviewMode
} from '../app/utils/attachmentPreviewPref'
import { parseContentDispositionFileName } from '../app/api/attachments'

const src = (p: string) => readFileSync(resolve(__dirname, '..', p), 'utf8')

function installStorage() {
  const store = new Map<string, string>()
  const localStorage = {
    getItem: (k: string) => store.get(k) ?? null,
    setItem: (k: string, v: string) => void store.set(k, v),
    removeItem: (k: string) => void store.delete(k)
  }
  ;(globalThis as unknown as { window: unknown }).window = { localStorage }
  return store
}

describe('attachment preview preference', () => {
  beforeEach(() => {
    installStorage()
  })

  it('defaults to drawer and persists changes', () => {
    expect(DEFAULT_ATTACHMENT_PREVIEW_MODE).toBe('drawer')
    expect(readAttachmentPreviewMode()).toBe('drawer')
    writeAttachmentPreviewMode('modal')
    expect(window.localStorage.getItem(ATTACHMENT_PREVIEW_MODE_STORAGE_KEY)).toBe('modal')
    expect(readAttachmentPreviewMode()).toBe('modal')
  })

  it('falls back to default on invalid stored value', () => {
    window.localStorage.setItem(ATTACHMENT_PREVIEW_MODE_STORAGE_KEY, 'sidebar')
    expect(readAttachmentPreviewMode()).toBe('drawer')
  })
})

describe('attachment preview helpers', () => {
  it('classifies by content type then extension', () => {
    expect(classifyAttachment('a.md', 'text/markdown')).toBe('markdown')
    expect(classifyAttachment('a.json', null)).toBe('json')
    expect(classifyAttachment('x', 'image/png')).toBe('image')
    expect(classifyAttachment('a.zip')).toBe('zip')
    expect(classifyAttachment('noext')).toBe('other')
    expect(isPreviewableKind('pdf')).toBe(false)
    expect(isPreviewableKind('markdown')).toBe(true)
  })

  it('formats file size and pretty json', () => {
    expect(formatFileSize(512)).toBe('512 B')
    expect(formatFileSize(2048)).toBe('2.0 KB')
    expect(formatFileSize(3 * 1024 * 1024)).toBe('3.0 MB')
    expect(formatFileSize(null)).toBe('—')
    expect(prettyJson('{"a":1}')).toBe('{\n  "a": 1\n}')
    expect(prettyJson('not json')).toBe('not json')
  })

  it('parses content disposition file names', () => {
    expect(parseContentDispositionFileName("attachment; filename*=UTF-8''%E6%96%87%E6%A1%A3.md")).toBe('文档.md')
    expect(parseContentDispositionFileName('attachment; filename="a.md"')).toBe('a.md')
    expect(parseContentDispositionFileName(null)).toBeNull()
  })

  it('keeps mobile fullscreen edge-to-edge for both modes', () => {
    for (const mode of ['drawer', 'modal'] as const) {
      const cls = previewPanelClass(mode, false)
      expect(cls).toContain(PREVIEW_MOBILE_FULLSCREEN_CLASS)
    }
    expect(PREVIEW_MOBILE_FULLSCREEN_CLASS).toBe('inset-0 w-screen h-dvh max-w-none rounded-none border-0')
    expect(previewPanelClass('drawer', false)).toContain('md:w-[min(860px,78vw)]')
    expect(previewPanelClass('drawer', true)).toContain('md:w-[86vw]')
    expect(previewPanelClass('modal', false)).toContain('md:rounded-lg')
  })
})

describe('attachment UI sources', () => {
  it('TaskAttachmentsBar renders nothing when empty and uses authenticated API', () => {
    const bar = src('app/components/TaskAttachmentsBar.vue')
    expect(bar).toContain('v-if="entries.length > 0"')
    expect(bar).toContain('formatFileSize')
    expect(bar).not.toMatch(/\bfetch\(/)
    expect(src('app/components/TaskDetailView.vue')).toContain('<TaskAttachmentsBar')
  })

  it('AttachmentPreviewHost supports in-place mode switch, Esc and markdown reuse', () => {
    const host = src('app/components/AttachmentPreviewHost.vue')
    expect(host).toContain('切换为弹窗')
    expect(host).toContain('切换为右侧面板')
    expect(host).toContain("event.key === 'Escape'")
    expect(host).toContain('<MarkdownContent')
    expect(host).toContain('URL.revokeObjectURL')
    expect(host).toContain('pt-safe')
    expect(host).not.toMatch(/\bfetch\(/)
    expect(host).not.toMatch(/rounded-(xl|2xl)/)
  })

  it('account settings expose the preview preference', () => {
    expect(src('app/pages/settings/account/index.vue')).toContain('<AttachmentPreviewPrefCard')
    expect(src('app/components/AttachmentPreviewPrefCard.vue')).toContain('附件预览默认方式')
  })
})
