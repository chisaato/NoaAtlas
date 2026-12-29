export const SHARE_TARGET_CACHE_NAME = 'noa-atlas-share-target-v1'

export interface SharedPayloadMeta {
  shareId: string
  title: string
  text: string
  url: string
  files: Array<{ key: string; name: string; type: string }>
  createdAt: number
}

export interface SharedPayload {
  shareId: string
  title: string
  text: string
  url: string
  files: File[]
}

export function mergeSharedIntoDraft(
  draft: { title: string; descriptionMd: string },
  payload: Pick<SharedPayload, 'title' | 'text' | 'url'>
): { title: string; descriptionMd: string } {
  const nextTitle = draft.title.trim()
    ? draft.title
    : (payload.title.trim() || payload.text.trim().split('\n')[0]?.slice(0, 80) || '')

  const bodyParts: string[] = []
  if (payload.text.trim()) bodyParts.push(payload.text.trim())
  if (payload.url.trim()) bodyParts.push(payload.url.trim())
  const incomingBody = bodyParts.join('\n\n')

  let nextBody = draft.descriptionMd
  if (incomingBody) {
    nextBody = draft.descriptionMd.trim()
      ? `${draft.descriptionMd.trim()}\n\n${incomingBody}`
      : incomingBody
  }

  return { title: nextTitle, descriptionMd: nextBody }
}

/**
 * 读取并立即清理 PWA share_target 暂存在 Cache Storage 中的分享载荷，避免刷新页面重复导入。
 */
export async function consumeSharedPayload(shareId?: string): Promise<SharedPayload | null> {
  if (typeof caches === 'undefined') return null
  try {
    const cache = await caches.open(SHARE_TARGET_CACHE_NAME)
    let metaKey = shareId ? `/__share/${shareId}/meta.json` : ''

    if (!metaKey) {
      const keys = await cache.keys()
      const metaKeys = keys
        .map(req => new URL(req.url).pathname)
        .filter(pathname => pathname.endsWith('/meta.json'))
        .sort()
      metaKey = metaKeys[metaKeys.length - 1] ?? ''
    }

    if (!metaKey) return null
    const metaRes = await cache.match(metaKey)
    if (!metaRes) return null

    const meta = (await metaRes.json()) as SharedPayloadMeta
    const files: File[] = []
    const toDelete = [metaKey]

    for (const fileMeta of meta.files ?? []) {
      toDelete.push(fileMeta.key)
      const fileRes = await cache.match(fileMeta.key)
      if (!fileRes) continue
      const blob = await fileRes.blob()
      const rawName = fileRes.headers.get('X-Share-Filename')
      const name = rawName ? decodeURIComponent(rawName) : (fileMeta.name || 'shared-file')
      files.push(new File([blob], name, { type: fileMeta.type || blob.type || 'application/octet-stream' }))
    }

    await Promise.all(toDelete.map(key => cache.delete(key)))
    return {
      shareId: meta.shareId,
      title: meta.title ?? '',
      text: meta.text ?? '',
      url: meta.url ?? '',
      files
    }
  } catch {
    return null
  }
}
