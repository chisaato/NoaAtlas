import { describe, expect, it } from 'vitest'
import {
  PWA_THEME_COLOR_DARK,
  PWA_THEME_COLOR_LIGHT,
  applyDocumentThemeColor,
  resolvePwaThemeColor
} from '../app/utils/pwaThemeColor'

interface FakeMeta {
  tagName: string
  attrs: Map<string, string>
  removed: boolean
  setAttribute: (name: string, value: string) => void
  getAttribute: (name: string) => string | null
  removeAttribute: (name: string) => void
  remove: () => void
}

function createFakeMeta(initial: Record<string, string>, list: FakeMeta[]): FakeMeta {
  const attrs = new Map(Object.entries(initial))
  const meta: FakeMeta = {
    tagName: 'META',
    attrs,
    removed: false,
    setAttribute(name, value) {
      attrs.set(name, value)
    },
    getAttribute(name) {
      return attrs.get(name) ?? null
    },
    removeAttribute(name) {
      attrs.delete(name)
    },
    remove() {
      meta.removed = true
      const idx = list.indexOf(meta)
      if (idx >= 0) list.splice(idx, 1)
    }
  }
  return meta
}

function createFakeDocument(initialMetas: Array<Record<string, string>> = []) {
  const children: FakeMeta[] = []
  for (const attrs of initialMetas) {
    children.push(createFakeMeta(attrs, children))
  }
  const doc = {
    head: {
      querySelectorAll(selector: string) {
        if (selector !== 'meta[name="theme-color"]') return []
        return children.filter(item => item.getAttribute('name') === 'theme-color')
      },
      appendChild(node: FakeMeta) {
        children.push(node)
        return node
      }
    },
    createElement(tag: string) {
      if (tag !== 'meta') throw new Error(`unexpected tag: ${tag}`)
      return createFakeMeta({}, children)
    }
  }
  return { doc: doc as unknown as Document, children }
}

describe('pwaThemeColor', () => {
  it('resolves explicit dark and light modes regardless of OS preference', () => {
    expect(resolvePwaThemeColor('dark', false)).toBe(PWA_THEME_COLOR_DARK)
    expect(resolvePwaThemeColor('dark', true)).toBe(PWA_THEME_COLOR_DARK)
    expect(resolvePwaThemeColor('light', true)).toBe(PWA_THEME_COLOR_LIGHT)
    expect(resolvePwaThemeColor('light', false)).toBe(PWA_THEME_COLOR_LIGHT)
  })

  it('falls back to prefersDark for system, unknown, empty, or undefined modes', () => {
    expect(resolvePwaThemeColor('system', true)).toBe(PWA_THEME_COLOR_DARK)
    expect(resolvePwaThemeColor('system', false)).toBe(PWA_THEME_COLOR_LIGHT)
    expect(resolvePwaThemeColor('unknown', true)).toBe(PWA_THEME_COLOR_DARK)
    expect(resolvePwaThemeColor('unknown', false)).toBe(PWA_THEME_COLOR_LIGHT)
    expect(resolvePwaThemeColor('', true)).toBe(PWA_THEME_COLOR_DARK)
    expect(resolvePwaThemeColor(undefined, false)).toBe(PWA_THEME_COLOR_LIGHT)
  })

  it('creates meta[name="theme-color"] when missing', () => {
    const { doc, children } = createFakeDocument()
    const meta = applyDocumentThemeColor(doc, PWA_THEME_COLOR_DARK)

    expect(children).toHaveLength(1)
    expect(meta.getAttribute('name')).toBe('theme-color')
    expect(meta.getAttribute('content')).toBe(PWA_THEME_COLOR_DARK)
    expect(meta.getAttribute('media')).toBeNull()
  })

  it('updates content, strips media attribute, and deduplicates existing tags', () => {
    const { doc, children } = createFakeDocument([
      { name: 'theme-color', content: '#f8fafc', media: '(prefers-color-scheme: light)' },
      { name: 'theme-color', content: '#111520', media: '(prefers-color-scheme: dark)' }
    ])
    const meta = applyDocumentThemeColor(doc, PWA_THEME_COLOR_DARK)

    expect(children).toHaveLength(1)
    expect(meta.getAttribute('content')).toBe(PWA_THEME_COLOR_DARK)
    expect(meta.getAttribute('media')).toBeNull()
  })
})
