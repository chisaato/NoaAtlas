// Noa.Atlas Service Worker
// 仅缓存同源静态资源与 App Shell，绝不缓存任何 /api/ 或跨域接口响应（避免泄露 Bearer Token 鉴权数据）
const CACHE_PREFIX = 'noa-atlas-shell-'
const DEFAULT_CACHE_NAME = `${CACHE_PREFIX}v3`
const META_CACHE_NAME = 'noa-atlas-sw-meta'
const SHARE_TARGET_CACHE_NAME = 'noa-atlas-share-target-v1'
const SHARE_TARGET_TTL_MS = 15 * 60 * 1000
const ACTIVE_CACHE_META_KEY = '/__atlas_active_cache__'
const APP_SHELL_FALLBACK_URLS = [
  '/',
  '/manifest.webmanifest',
  '/icon.svg',
  '/pwa-192x192.png',
  '/pwa-512x512.png',
  '/apple-touch-icon.png',
]

let cachedActiveName = null

function isSafeStaticUrl(urlPath) {
  if (typeof urlPath !== 'string' || !urlPath.startsWith('/')) return false
  if (urlPath.startsWith('/api/')) return false
  if (urlPath.startsWith('/__nuxt')) return false
  if (urlPath.endsWith('.map')) return false
  return true
}

async function saveActiveCacheName(cacheName) {
  cachedActiveName = cacheName
  try {
    const meta = await caches.open(META_CACHE_NAME)
    await meta.put(ACTIVE_CACHE_META_KEY, new Response(cacheName, { headers: { 'Content-Type': 'text/plain' } }))
  } catch {
    // 忽略元数据写入异常
  }
}

async function readSavedActiveCacheName() {
  if (cachedActiveName) return cachedActiveName
  try {
    const meta = await caches.open(META_CACHE_NAME)
    const res = await meta.match(ACTIVE_CACHE_META_KEY)
    if (res) {
      const name = (await res.text()).trim()
      if (name && name.startsWith(CACHE_PREFIX)) {
        cachedActiveName = name
        return name
      }
    }
  } catch {
    // 忽略读取异常
  }
  return null
}

async function resolvePrecacheTarget() {
  try {
    const res = await fetch('/precache-manifest.json', { cache: 'no-store' })
    if (res.ok) {
      const data = await res.json()
      const version = typeof data?.version === 'string' && data.version.trim() ? data.version.trim() : 'v2'
      const manifestUrls = Array.isArray(data?.urls) ? data.urls.filter(isSafeStaticUrl) : []
      return {
        fromManifest: true,
        cacheName: `${CACHE_PREFIX}${version}`,
        urls: Array.from(new Set(['/', ...APP_SHELL_FALLBACK_URLS, ...manifestUrls])),
      }
    }
  } catch {
    // 忽略清单读取失败，回退至已记录的活跃缓存或最小 App Shell
  }
  const saved = await readSavedActiveCacheName()
  return {
    fromManifest: false,
    cacheName: saved || DEFAULT_CACHE_NAME,
    urls: APP_SHELL_FALLBACK_URLS,
  }
}

async function getActiveCacheName() {
  const saved = await readSavedActiveCacheName()
  if (saved) return saved
  const keys = await caches.keys()
  const ours = keys.filter((key) => key.startsWith(CACHE_PREFIX))
  return ours.length > 0 ? ours[ours.length - 1] : DEFAULT_CACHE_NAME
}

self.addEventListener('install', (event) => {
  event.waitUntil(
    (async () => {
      const { cacheName, urls } = await resolvePrecacheTarget()
      const cache = await caches.open(cacheName)
      await Promise.allSettled(
        urls.map(async (url) => {
          try {
            const res = await fetch(url, { cache: 'reload' })
            if (res.ok) {
              await cache.put(url, res)
            }
          } catch {
            // 单个可选静态资产失败不阻断整体安装
          }
        })
      )
      await saveActiveCacheName(cacheName)
    })()
  )
})

self.addEventListener('activate', (event) => {
  event.waitUntil(
    (async () => {
      // 优先保留 install 阶段记录的活跃缓存名；仅当显式拿到新清单且其已存在时切换，防止离线 activate 误删新版预缓存
      const saved = await readSavedActiveCacheName()
      let keepCacheName = saved
      if (!keepCacheName) {
        const target = await resolvePrecacheTarget()
        keepCacheName = target.cacheName
        if (target.fromManifest) {
          await saveActiveCacheName(keepCacheName)
        }
      }
      const keys = await caches.keys()
      if (keepCacheName && keys.includes(keepCacheName)) {
        await Promise.all(
          keys
            .filter((key) => key.startsWith(CACHE_PREFIX) && key !== keepCacheName)
            .map((key) => caches.delete(key))
        )
      }
      await self.clients.claim()
    })()
  )
})

self.addEventListener('message', (event) => {
  if (event.data && event.data.type === 'SKIP_WAITING') {
    self.skipWaiting()
  }
})

async function pruneExpiredShareEntries(cache, now) {
  const keys = await cache.keys()
  const expiredIds = new Set()
  for (const req of keys) {
    const pathname = new URL(req.url).pathname
    if (!pathname.endsWith('/meta.json')) continue
    try {
      const res = await cache.match(req)
      if (!res) continue
      const data = await res.json()
      if (!data?.createdAt || now - Number(data.createdAt) > SHARE_TARGET_TTL_MS) {
        const prefix = pathname.slice(0, -'/meta.json'.length)
        expiredIds.add(prefix)
      }
    } catch {
      expiredIds.add(pathname.slice(0, -'/meta.json'.length))
    }
  }
  if (expiredIds.size === 0) return
  await Promise.all(
    keys
      .filter((req) => {
        const pathname = new URL(req.url).pathname
        return Array.from(expiredIds).some((prefix) => pathname.startsWith(`${prefix}/`))
      })
      .map((req) => cache.delete(req))
  )
}

async function handleShareTargetPost(request) {
  const formData = await request.formData()
  const shareId = `${Date.now()}-${Math.random().toString(36).slice(2, 10)}`
  const now = Date.now()
  const title = String(formData.get('title') ?? '').trim()
  const text = String(formData.get('text') ?? '').trim()
  const url = String(formData.get('url') ?? '').trim()
  const rawFiles = formData.getAll('media').filter((item) => item && typeof item === 'object' && 'arrayBuffer' in item)

  const cache = await caches.open(SHARE_TARGET_CACHE_NAME)
  await pruneExpiredShareEntries(cache, now)

  const fileEntries = []
  for (let i = 0; i < rawFiles.length; i += 1) {
    const file = rawFiles[i]
    const fileName = file.name || `shared-${i + 1}`
    const contentType = file.type || 'application/octet-stream'
    const keyPath = `/__share/${shareId}/file/${i}`
    await cache.put(
      keyPath,
      new Response(file, {
        headers: {
          'Content-Type': contentType,
          'X-Share-Filename': encodeURIComponent(fileName)
        }
      })
    )
    fileEntries.push({ key: keyPath, name: fileName, type: contentType })
  }

  await cache.put(
    `/__share/${shareId}/meta.json`,
    new Response(
      JSON.stringify({ shareId, title, text, url, files: fileEntries, createdAt: now }),
      { headers: { 'Content-Type': 'application/json' } }
    )
  )

  return Response.redirect(`/tasks/new?shared=1&shareId=${encodeURIComponent(shareId)}`, 303)
}

self.addEventListener('fetch', (event) => {
  const { request } = event
  const url = new URL(request.url)

  // 跨域请求（含独立域名的后端 API）直接放行，不做缓存
  if (url.origin !== self.location.origin) return

  // 在非 GET 早退之前拦截 PWA share_target POST，缓存载荷后 303 跳转至新建任务页
  if (request.method === 'POST' && url.pathname === '/share-target') {
    event.respondWith(
      handleShareTargetPost(request).catch(() => Response.redirect('/tasks/new', 303))
    )
    return
  }

  if (request.method !== 'GET') return

  // 跳过 API 代理、预缓存清单、Vite HMR、Nuxt 开发端点
  if (
    url.pathname.startsWith('/api/') ||
    url.pathname === '/precache-manifest.json' ||
    url.pathname.startsWith('/@') ||
    url.pathname.startsWith('/__nuxt') ||
    url.pathname.includes('hot-update')
  ) {
    return
  }

  // 页面导航请求：Network-First，离线时回退到缓存的页面或根 App Shell
  if (request.mode === 'navigate') {
    event.respondWith(
      fetch(request)
        .then(async (response) => {
          if (response.ok) {
            const copy = response.clone()
            const cacheName = await getActiveCacheName()
            caches.open(cacheName).then((cache) => cache.put('/', copy)).catch(() => undefined)
          }
          return response
        })
        .catch(async () => {
          const cached = await caches.match(request)
          if (cached) return cached
          const shell = await caches.match('/')
          if (shell) return shell
          return new Response('当前处于离线状态，请检查网络后重试。', {
            status: 503,
            headers: { 'Content-Type': 'text/plain; charset=utf-8' },
          })
        })
    )
    return
  }

  // 带内容哈希的 Nuxt 构建产物与静态图标：Cache-First，后台缺失时回源并缓存
  const isImmutableAsset =
    url.pathname.startsWith('/_nuxt/') ||
    url.pathname.endsWith('.png') ||
    url.pathname.endsWith('.svg') ||
    url.pathname.endsWith('.ico') ||
    url.pathname.endsWith('.webmanifest') ||
    url.pathname.endsWith('.woff2')

  if (isImmutableAsset) {
    event.respondWith(
      caches.match(request).then((cached) => {
        if (cached) return cached
        return fetch(request).then(async (response) => {
          if (response.ok) {
            const copy = response.clone()
            const cacheName = await getActiveCacheName()
            caches.open(cacheName).then((cache) => cache.put(request, copy)).catch(() => undefined)
          }
          return response
        })
      })
    )
  }
})
