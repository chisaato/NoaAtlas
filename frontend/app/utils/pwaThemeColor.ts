export const PWA_THEME_COLOR_LIGHT = '#f8fafc'
export const PWA_THEME_COLOR_DARK = '#111520'

export function resolvePwaThemeColor(
  mode: string | null | undefined,
  prefersDark = false
): string {
  if (mode === 'dark') return PWA_THEME_COLOR_DARK
  if (mode === 'light') return PWA_THEME_COLOR_LIGHT
  return prefersDark ? PWA_THEME_COLOR_DARK : PWA_THEME_COLOR_LIGHT
}

export function applyDocumentThemeColor(doc: Document, color: string): HTMLMetaElement {
  const metas = doc.head.querySelectorAll('meta[name="theme-color"]')
  let meta = metas[0] as HTMLMetaElement | undefined
  if (!meta) {
    meta = doc.createElement('meta')
    meta.setAttribute('name', 'theme-color')
    doc.head.appendChild(meta)
  }
  meta.removeAttribute('media')
  meta.setAttribute('content', color)
  for (let i = 1; i < metas.length; i += 1) {
    metas[i]?.remove()
  }
  return meta
}
