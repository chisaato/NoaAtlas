import { createHash } from 'node:crypto'
import { readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs'
import { join, relative, sep } from 'node:path'

const APP_SHELL_ALLOWLIST = new Set([
  '/manifest.webmanifest',
  '/icon.svg',
  '/favicon.ico',
  '/apple-touch-icon.png',
  '/pwa-192x192.png',
  '/pwa-512x512.png'
])

export function isEligiblePrecachePath(urlPath) {
  if (!urlPath.startsWith('/')) return false
  if (urlPath.startsWith('/api/')) return false
  if (urlPath.startsWith('/__nuxt')) return false
  if (urlPath.endsWith('.map')) return false
  if (urlPath === '/precache-manifest.json' || urlPath === '/sw.js') return false

  if (APP_SHELL_ALLOWLIST.has(urlPath)) {
    return true
  }
  if (urlPath.startsWith('/_nuxt/')) {
    return urlPath.endsWith('.js') || urlPath.endsWith('.css') || urlPath.endsWith('.woff2')
  }
  if (urlPath.startsWith('/icons/')) {
    return urlPath.endsWith('.png') || urlPath.endsWith('.svg') || urlPath.endsWith('.ico') || urlPath.endsWith('.webp')
  }
  return false
}

function collectFiles(dir) {
  const results = []
  let entries
  try {
    entries = readdirSync(dir)
  } catch {
    return results
  }
  for (const name of entries) {
    const fullPath = join(dir, name)
    let stat
    try {
      stat = statSync(fullPath)
    } catch {
      continue
    }
    if (stat.isDirectory()) {
      results.push(...collectFiles(fullPath))
    } else if (stat.isFile()) {
      results.push(fullPath)
    }
  }
  return results
}

export function buildPrecacheManifest(publicDir, now = new Date()) {
  const files = collectFiles(publicDir)
  const urls = []
  const hasher = createHash('sha256')

  const matched = files
    .map((filePath) => {
      const rel = relative(publicDir, filePath).split(sep).join('/')
      const urlPath = `/${rel}`
      return { filePath, urlPath }
    })
    .filter(item => isEligiblePrecachePath(item.urlPath))
    .sort((a, b) => a.urlPath.localeCompare(b.urlPath))

  for (const item of matched) {
    urls.push(item.urlPath)
    hasher.update(item.urlPath)
    hasher.update(':')
    hasher.update(readFileSync(item.filePath))
    hasher.update('\n')
  }

  const version = hasher.digest('hex').slice(0, 12)
  return {
    version,
    generatedAt: now.toISOString(),
    urls
  }
}

export function writePrecacheManifest(publicDir) {
  const manifest = buildPrecacheManifest(publicDir)
  writeFileSync(
    join(publicDir, 'precache-manifest.json'),
    JSON.stringify(manifest, null, 2),
    'utf8'
  )
  return manifest
}
