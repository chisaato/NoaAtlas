import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  DEFAULT_THEME_ACCENT_HEX,
  PALETTE_SHADES,
  THEME_ACCENT_PRESETS,
  generateOklchScale,
  getContrastRatio,
  getReadableForeground,
  getRelativeLuminance,
  normalizeHexColor
} from '../app/utils/themePalette'

describe('themePalette OKLCH generator', () => {
  it('normalizes valid 3-digit and 6-digit hex colors and rejects invalid input', () => {
    expect(normalizeHexColor('#2563eb')).toBe('#2563EB')
    expect(normalizeHexColor('2563eb')).toBe('#2563EB')
    expect(normalizeHexColor('#0af')).toBe('#00AAFF')
    expect(normalizeHexColor('fff')).toBe('#FFFFFF')
    expect(normalizeHexColor('#12345')).toBeNull()
    expect(normalizeHexColor('not-a-color')).toBeNull()
    expect(normalizeHexColor('')).toBeNull()
  })

  it('produces valid monotonic 11-shade sRGB hex scales for all presets and extreme colors', () => {
    const inputs = [
      DEFAULT_THEME_ACCENT_HEX,
      ...THEME_ACCENT_PRESETS.map(p => p.hex),
      '#00FF00',
      '#22C55E',
      '#FFFF00',
      '#00FFFF',
      '#FF00FF',
      '#000000',
      '#111111',
      '#EEEEEE',
      '#FFFFFF'
    ]

    for (const hex of inputs) {
      const scale = generateOklchScale(hex)
      for (const shade of PALETTE_SHADES) {
        expect(scale[shade], `${hex} shade ${shade}`).toMatch(/^#[0-9A-F]{6}$/)
      }
      // 明度应从 50 到 950 单调递减
      for (let i = 0; i < PALETTE_SHADES.length - 1; i++) {
        const lighter = getRelativeLuminance(scale[PALETTE_SHADES[i]!])
        const darker = getRelativeLuminance(scale[PALETTE_SHADES[i + 1]!])
        expect(lighter, `${hex} ${PALETTE_SHADES[i]} > ${PALETTE_SHADES[i + 1]}`).toBeGreaterThan(darker)
      }
      // 浅色 500 对 #F8FAFC / #FFFFFF 以及深色 400 对 #0B1120 均须达到 WCAG AA (>= 4.5:1)
      expect(getContrastRatio(scale[500], '#F8FAFC'), `${hex} shade 500 on #F8FAFC`).toBeGreaterThanOrEqual(4.5)
      expect(getContrastRatio(scale[500], '#FFFFFF'), `${hex} shade 500 on #FFFFFF`).toBeGreaterThanOrEqual(4.5)
      expect(getContrastRatio(scale[400], '#0B1120'), `${hex} shade 400 on #0B1120`).toBeGreaterThanOrEqual(4.5)
      expect(getContrastRatio(scale[500], getReadableForeground(scale[500])), `${hex} shade 500 fg`).toBeGreaterThanOrEqual(4.5)
      expect(getContrastRatio(scale[400], getReadableForeground(scale[400])), `${hex} shade 400 fg`).toBeGreaterThanOrEqual(4.5)
    }
  })

  it('ensures dark-mode accent text stays readable on dark surface', () => {
    for (const preset of THEME_ACCENT_PRESETS) {
      const scale = generateOklchScale(preset.hex)
      expect(getContrastRatio(scale[400], '#0B1120'), preset.id).toBeGreaterThanOrEqual(4.5)
    }
  })

  it('forbids pairing bg-primary with hardcoded text-white in app source', () => {
    const appRoot = resolve(import.meta.dirname, '../app')
    const offenders: string[] = []

    function walk(dir: string) {
      for (const entry of readdirSync(dir)) {
        const full = join(dir, entry)
        const st = statSync(full)
        if (st.isDirectory()) {
          walk(full)
        } else if (full.endsWith('.vue') || full.endsWith('.ts')) {
          const lines = readFileSync(full, 'utf8').split(/\r?\n/)
          lines.forEach((line, idx) => {
            if (/\bbg-primary\b/.test(line) && /\btext-white\b/.test(line)) {
              offenders.push(`${full}:${idx + 1}`)
            }
          })
        }
      }
    }

    walk(appRoot)
    expect(offenders).toEqual([])
  })
})
