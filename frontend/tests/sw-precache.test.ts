import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import { buildPrecacheManifest, isEligiblePrecachePath } from '../scripts/precacheManifest.mjs'

describe('Service Worker precache manifest & safety guards', () => {
  it('filters eligible static assets and strictly excludes /api/, sourcemaps, and sw.js', () => {
    expect(isEligiblePrecachePath('/_nuxt/entry.abc123.js')).toBe(true)
    expect(isEligiblePrecachePath('/_nuxt/main.abc123.css')).toBe(true)
    expect(isEligiblePrecachePath('/manifest.webmanifest')).toBe(true)
    expect(isEligiblePrecachePath('/icon.svg')).toBe(true)

    expect(isEligiblePrecachePath('/api/tasks')).toBe(false)
    expect(isEligiblePrecachePath('/_nuxt/entry.abc123.js.map')).toBe(false)
    expect(isEligiblePrecachePath('/sw.js')).toBe(false)
    expect(isEligiblePrecachePath('/precache-manifest.json')).toBe(false)
  })

  it('builds deterministic versioned manifest from output directory', () => {
    const dir = mkdtempSync(join(tmpdir(), 'noa-precache-'))
    try {
      mkdirSync(join(dir, '_nuxt'), { recursive: true })
      mkdirSync(join(dir, 'api'), { recursive: true })
      writeFileSync(join(dir, '_nuxt', 'app.js'), 'console.log(1)')
      writeFileSync(join(dir, '_nuxt', 'app.js.map'), '{}')
      writeFileSync(join(dir, '_nuxt', 'app.css'), 'body{}')
      writeFileSync(join(dir, 'manifest.webmanifest'), '{}')
      writeFileSync(join(dir, 'api', 'tasks.json'), '[]')

      const m1 = buildPrecacheManifest(dir, new Date('2026-12-27T00:00:00Z'))
      const m2 = buildPrecacheManifest(dir, new Date('2026-12-27T00:00:00Z'))
      expect(m1.version).toBe(m2.version)
      expect(m1.urls).toEqual(['/_nuxt/app.css', '/_nuxt/app.js', '/manifest.webmanifest'])
      expect(m1.urls.some(u => u.includes('/api/'))).toBe(false)
      expect(m1.urls.some(u => u.endsWith('.map'))).toBe(false)
    } finally {
      rmSync(dir, { recursive: true, force: true })
    }
  })

  it('sw.js consumes precache-manifest.json and strictly bypasses cross-origin and /api/ requests', () => {
    const sw = readFileSync(resolve(process.cwd(), 'public/sw.js'), 'utf8')
    expect(sw).toContain('/precache-manifest.json')
    expect(sw).toContain("url.origin !== self.location.origin")
    expect(sw).toContain("url.pathname.startsWith('/api/')")
    expect(sw).toContain("request.method !== 'GET'")
  })
})
