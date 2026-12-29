import { afterEach, describe, expect, it } from 'vitest'
import { consumeSharedPayload, mergeSharedIntoDraft } from '../app/utils/shareTarget'

describe('shareTarget helpers', () => {
  const originalCaches = (globalThis as unknown as { caches?: unknown }).caches

  afterEach(() => {
    if (originalCaches === undefined) {
      delete (globalThis as unknown as { caches?: unknown }).caches
    } else {
      ;(globalThis as unknown as { caches?: unknown }).caches = originalCaches
    }
  })

  it('merges shared payload non-destructively into draft', () => {
    expect(mergeSharedIntoDraft(
      { title: '', descriptionMd: '' },
      { title: 'Bug 截图', text: '复现步骤', url: 'https://example.com' }
    )).toEqual({
      title: 'Bug 截图',
      descriptionMd: '复现步骤\n\nhttps://example.com'
    })

    expect(mergeSharedIntoDraft(
      { title: '已有标题', descriptionMd: '已有正文' },
      { title: '新标题', text: '附加文本', url: '' }
    )).toEqual({
      title: '已有标题',
      descriptionMd: '已有正文\n\n附加文本'
    })
  })

  it('reads and immediately deletes cached share entries', async () => {
    const store = new Map<string, Response>()
    store.set(
      '/__share/s1/meta.json',
      new Response(JSON.stringify({
        shareId: 's1',
        title: '来自相册',
        text: '测试图片',
        url: '',
        files: [{ key: '/__share/s1/file/0', name: 'pic.png', type: 'image/png' }],
        createdAt: Date.now()
      }), { headers: { 'Content-Type': 'application/json' } })
    )
    store.set(
      '/__share/s1/file/0',
      new Response(new Uint8Array([1, 2, 3]), {
        headers: {
          'Content-Type': 'image/png',
          'X-Share-Filename': encodeURIComponent('截图.png')
        }
      })
    )

    const mockCache = {
      keys: async () => Array.from(store.keys()).map(k => new Request(`https://app.test${k}`)),
      match: async (k: string) => store.get(k)?.clone() ?? undefined,
      delete: async (k: string) => store.delete(k)
    }
    ;(globalThis as unknown as { caches: unknown }).caches = {
      open: async () => mockCache
    }

    const payload = await consumeSharedPayload('s1')
    expect(payload).not.toBeNull()
    expect(payload!.title).toBe('来自相册')
    expect(payload!.files).toHaveLength(1)
    expect(payload!.files[0]!.name).toBe('截图.png')
    expect(store.size).toBe(0)
  })
})
