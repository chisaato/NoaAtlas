export const ATTACHMENT_ACCEPT = 'image/png,image/jpeg,image/webp,image/gif,application/pdf,application/zip,text/plain,text/markdown,application/json'

export function formatAttachmentMarkdown(fileName: string, url: string, isImage: boolean): string {
  const safeName = fileName.replace(/[\[\]]/g, '\\$&')
  return isImage ? `![${safeName}](${url})` : `[${safeName}](${url})`
}

export function isSafeMarkdownUrl(rawUrl: string): boolean {
  const trimmed = rawUrl.trim()
  if (!trimmed) return false
  if (trimmed.startsWith('/api/')) return true
  try {
    const parsed = new URL(trimmed)
    return parsed.protocol === 'http:' || parsed.protocol === 'https:'
  } catch {
    return false
  }
}

export function isProtectedAttachmentUrl(rawUrl: string, apiBaseUrl?: string): boolean {
  const trimmed = rawUrl.trim()
  if (!trimmed) return false
  if (trimmed.startsWith('/api/attachments/')) return true

  const base = (apiBaseUrl ?? '').trim().replace(/\/+$/, '')
  if (!base) return false
  try {
    const target = new URL(trimmed)
    const apiOrigin = new URL(base)
    return (
      target.origin === apiOrigin.origin
      && target.pathname.startsWith('/api/attachments/')
    )
  } catch {
    return false
  }
}

export function insertMarkdownAtCursor(
  source: string,
  snippet: string,
  selectionStart: number | null,
  selectionEnd: number | null
): { value: string; cursor: number } {
  const start = selectionStart !== null && selectionStart >= 0 ? Math.min(selectionStart, source.length) : source.length
  const end = selectionEnd !== null && selectionEnd >= start ? Math.min(selectionEnd, source.length) : start
  const before = source.slice(0, start)
  const after = source.slice(end)
  const needsLeadingNewline = before.length > 0 && !before.endsWith('\n')
  const needsTrailingNewline = after.length > 0 && !after.startsWith('\n')
  const inserted = `${needsLeadingNewline ? '\n' : ''}${snippet}${needsTrailingNewline ? '\n' : ''}`
  const value = `${before}${inserted}${after}`
  return {
    value,
    cursor: before.length + inserted.length
  }
}
