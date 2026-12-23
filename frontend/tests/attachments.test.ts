import { describe, expect, it, vi } from 'vitest'
import {
  formatAttachmentMarkdown,
  insertMarkdownAtCursor,
  isProtectedAttachmentUrl,
  isSafeMarkdownUrl
} from '../app/utils/attachments'
import { createAtlasAuthClient } from '../app/utils/authClient'

describe('attachment helpers', () => {
  it('formats image and non-image markdown snippets and escapes brackets', () => {
    expect(formatAttachmentMarkdown('demo [1].png', 'https://api.noa.test/api/attachments/1', true))
      .toBe('![demo \\[1\\].png](https://api.noa.test/api/attachments/1)')
    expect(formatAttachmentMarkdown('report.pdf', 'https://api.noa.test/api/attachments/2', false))
      .toBe('[report.pdf](https://api.noa.test/api/attachments/2)')
  })

  it('validates safe markdown urls and rejects javascript/data schemes', () => {
    expect(isSafeMarkdownUrl('/api/attachments/123')).toBe(true)
    expect(isSafeMarkdownUrl('https://cdn.example.com/a.png')).toBe(true)
    expect(isSafeMarkdownUrl('http://localhost:5000/api/attachments/1')).toBe(true)
    expect(isSafeMarkdownUrl('javascript:alert(1)')).toBe(false)
    expect(isSafeMarkdownUrl('data:text/html,<script>alert(1)</script>')).toBe(false)
  })

  it('detects protected attachment urls using origin match', () => {
    expect(isProtectedAttachmentUrl('/api/attachments/abc', 'https://api.noa.test')).toBe(true)
    expect(isProtectedAttachmentUrl('https://api.noa.test/api/attachments/abc', 'https://api.noa.test')).toBe(true)
    expect(isProtectedAttachmentUrl('https://cdn.other.test/api/attachments/abc', 'https://api.noa.test')).toBe(false)
    expect(isProtectedAttachmentUrl('https://api.noa.test/other/path.png', 'https://api.noa.test')).toBe(false)
  })

  it('inserts snippet at cursor with clean line breaks', () => {
    const res = insertMarkdownAtCursor('Hello world', '![a](url)', 5, 5)
    expect(res.value).toBe('Hello\n![a](url)\n world')
    expect(res.cursor).toBe('Hello\n![a](url)\n'.length)
  })

  it('preserves browser boundary when authFetch uploads FormData', async () => {
    let seenContentType: string | null = null
    let seenAuth: string | null = null
    const fetchImpl = vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      const headers = new Headers(init?.headers)
      seenContentType = headers.get('Content-Type')
      seenAuth = headers.get('Authorization')
      return new Response(JSON.stringify({ id: '1' }), { status: 201 })
    })

    const client = createAtlasAuthClient({
      apiBaseUrl: 'https://api.noa.test',
      fetchImpl,
      storage: null,
      locks: null,
      createChannel: () => null
    })
    client.applySession({
      accessToken: 'tok-123',
      accessExpiresAt: '2099-01-01T00:00:00Z',
      refreshToken: 'ref-123',
      refreshExpiresAt: '2099-02-01T00:00:00Z',
      user: {
        principalId: '01900000-0000-7000-8000-000000000001',
        username: 'alice',
        displayName: 'Alice',
        email: null,
        kind: 'Human',
        isInstanceAdmin: false,
        hasPassword: true
      }
    })

    const form = new FormData()
    form.append('file', new Blob(['png'], { type: 'image/png' }), 'a.png')
    const res = await client.authFetch('/api/attachments', { method: 'POST', body: form })
    expect(res.status).toBe(201)
    expect(seenContentType).toBeNull()
    expect(seenAuth).toBe('Bearer tok-123')
    client.dispose()
  })
})
