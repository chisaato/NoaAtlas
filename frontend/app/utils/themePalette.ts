export const PALETTE_SHADES = [50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 950] as const
export type PaletteShade = (typeof PALETTE_SHADES)[number]
export type ColorScale = Record<PaletteShade, string>

export interface ThemeAccentPreset {
  id: string
  name: string
  description: string
  hex: string
  isDefault?: boolean
}

export const DEFAULT_THEME_ACCENT_ID = 'noa-blue'
export const DEFAULT_THEME_ACCENT_HEX = '#2563EB'

export const THEME_ACCENT_PRESETS: ThemeAccentPreset[] = [
  {
    id: 'noa-blue',
    name: '生盐诺亚蓝',
    description: '清澈理性的研讨会主色',
    hex: '#2563EB',
    isDefault: true
  },
  {
    id: 'sky-azure',
    name: '晴空天蓝',
    description: '明亮通透的蔚蓝色阶',
    hex: '#0284C7'
  },
  {
    id: 'indigo-ink',
    name: '靛青墨蓝',
    description: '沉稳专注的深蓝紫调',
    hex: '#4F46E5'
  },
  {
    id: 'emerald-mint',
    name: '青碧薄荷',
    description: '清晰舒缓的自然绿意',
    hex: '#059669'
  },
  {
    id: 'amber-gold',
    name: '琥珀暖金',
    description: '高辨识度的暖调橙金',
    hex: '#D97706'
  },
  {
    id: 'rose-coral',
    name: '绯樱珊瑚',
    description: '鲜明柔和的玫瑰红调',
    hex: '#E11D48'
  },
  {
    id: 'violet-iris',
    name: '鸢尾暮紫',
    description: '轻盈现代的蓝紫渐变',
    hex: '#7C3AED'
  }
]

// 目标明度锚点（OKLCH L），确保 500 在浅色底足够醒目且可配白字，400 在深色底保持清晰易读
const SHADE_TARGETS: Record<PaletteShade, { lightness: number; chromaFactor: number }> = {
  50: { lightness: 0.968, chromaFactor: 0.16 },
  100: { lightness: 0.932, chromaFactor: 0.28 },
  200: { lightness: 0.87, chromaFactor: 0.48 },
  300: { lightness: 0.795, chromaFactor: 0.7 },
  400: { lightness: 0.715, chromaFactor: 0.92 },
  500: { lightness: 0.545, chromaFactor: 1.0 },
  600: { lightness: 0.495, chromaFactor: 0.98 },
  700: { lightness: 0.425, chromaFactor: 0.88 },
  800: { lightness: 0.355, chromaFactor: 0.74 },
  900: { lightness: 0.295, chromaFactor: 0.58 },
  950: { lightness: 0.215, chromaFactor: 0.4 }
}

interface Rgb {
  r: number
  g: number
  b: number
}

interface Oklab {
  l: number
  a: number
  b: number
}

interface Oklch {
  l: number
  c: number
  h: number
}

export function normalizeHexColor(raw: string | null | undefined): string | null {
  if (!raw) return null
  const trimmed = raw.trim()
  if (/^#[0-9a-fA-F]{6}$/.test(trimmed)) {
    return trimmed.toUpperCase()
  }
  if (/^[0-9a-fA-F]{6}$/.test(trimmed)) {
    return `#${trimmed.toUpperCase()}`
  }
  const shortMatch = trimmed.match(/^#?([0-9a-fA-F]{3})$/)
  if (shortMatch) {
    const [r, g, b] = shortMatch[1]!.toUpperCase().split('')
    return `#${r}${r}${g}${g}${b}${b}`
  }
  return null
}

function hexToRgb(hex: string): Rgb {
  const norm = normalizeHexColor(hex) ?? DEFAULT_THEME_ACCENT_HEX
  return {
    r: Number.parseInt(norm.slice(1, 3), 16) / 255,
    g: Number.parseInt(norm.slice(3, 5), 16) / 255,
    b: Number.parseInt(norm.slice(5, 7), 16) / 255
  }
}

function clamp01(v: number): number {
  return Math.min(1, Math.max(0, v))
}

function rgbToHex(rgb: Rgb): string {
  const toByte = (v: number) => Math.round(clamp01(v) * 255).toString(16).padStart(2, '0')
  return `#${toByte(rgb.r)}${toByte(rgb.g)}${toByte(rgb.b)}`.toUpperCase()
}

function srgbToLinear(c: number): number {
  return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4
}

function linearToSrgb(c: number): number {
  return c <= 0.0031308 ? 12.92 * c : 1.055 * (c ** (1 / 2.4)) - 0.055
}

// Björn Ottosson OKLab 转换矩阵（标准 D65）
function srgbToOklab(rgb: Rgb): Oklab {
  const r = srgbToLinear(rgb.r)
  const g = srgbToLinear(rgb.g)
  const b = srgbToLinear(rgb.b)

  const l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
  const m = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
  const s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)

  return {
    l: 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s,
    a: 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s,
    b: 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s
  }
}

function oklabToLinearRgb(lab: Oklab): Rgb {
  const l = (lab.l + 0.3963377774 * lab.a + 0.2158037573 * lab.b) ** 3
  const m = (lab.l - 0.1055613458 * lab.a - 0.0638541728 * lab.b) ** 3
  const s = (lab.l - 0.0894841775 * lab.a - 1.291485548 * lab.b) ** 3

  return {
    r: 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
    g: -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
    b: -0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s
  }
}

function oklabToOklch(lab: Oklab): Oklch {
  const c = Math.sqrt(lab.a * lab.a + lab.b * lab.b)
  const h = (Math.atan2(lab.b, lab.a) * 180) / Math.PI
  return {
    l: lab.l,
    c,
    h: h < 0 ? h + 360 : h
  }
}

function oklchToOklab(lch: Oklch): Oklab {
  const rad = (lch.h * Math.PI) / 180
  return {
    l: lch.l,
    a: lch.c * Math.cos(rad),
    b: lch.c * Math.sin(rad)
  }
}

function isInLinearSrgbGamut(rgb: Rgb): boolean {
  const eps = -0.0001
  const max = 1.0001
  return rgb.r >= eps && rgb.r <= max
    && rgb.g >= eps && rgb.g <= max
    && rgb.b >= eps && rgb.b <= max
}

// 二分查找当前 (L, H) 在 sRGB 色域内可安全呈现的最大彩度，防止越界截断造成色相偏移
export function clampChromaToSrgbGamut(lightness: number, chroma: number, hue: number): Rgb {
  const target = oklchToOklab({ l: lightness, c: chroma, h: hue })
  const direct = oklabToLinearRgb(target)
  if (isInLinearSrgbGamut(direct)) {
    return {
      r: linearToSrgb(clamp01(direct.r)),
      g: linearToSrgb(clamp01(direct.g)),
      b: linearToSrgb(clamp01(direct.b))
    }
  }

  let lo = 0
  let hi = chroma
  let best = oklabToLinearRgb({ l: lightness, a: 0, b: 0 })

  for (let i = 0; i < 18; i++) {
    const mid = (lo + hi) / 2
    const candidate = oklabToLinearRgb(oklchToOklab({ l: lightness, c: mid, h: hue }))
    if (isInLinearSrgbGamut(candidate)) {
      best = candidate
      lo = mid
    } else {
      hi = mid
    }
  }

  return {
    r: linearToSrgb(clamp01(best.r)),
    g: linearToSrgb(clamp01(best.g)),
    b: linearToSrgb(clamp01(best.b))
  }
}

function findMaxLightnessForContrast(
  initialL: number,
  minL: number,
  chroma: number,
  hue: number,
  surfaceHex: string,
  minRatio: number
): { lightness: number; hex: string } {
  const initialHex = rgbToHex(clampChromaToSrgbGamut(initialL, chroma, hue))
  if (getContrastRatio(initialHex, surfaceHex) >= minRatio) {
    return { lightness: initialL, hex: initialHex }
  }

  let lo = minL
  let hi = initialL
  let bestL = minL
  let bestHex = rgbToHex(clampChromaToSrgbGamut(minL, chroma, hue))

  for (let i = 0; i < 18; i++) {
    const mid = (lo + hi) / 2
    const candidateHex = rgbToHex(clampChromaToSrgbGamut(mid, chroma, hue))
    if (getContrastRatio(candidateHex, surfaceHex) >= minRatio) {
      bestL = mid
      bestHex = candidateHex
      lo = mid
    } else {
      hi = mid
    }
  }

  return { lightness: bestL, hex: bestHex }
}

function findMinLightnessForContrast(
  initialL: number,
  maxL: number,
  chroma: number,
  hue: number,
  surfaceHex: string,
  minRatio: number
): { lightness: number; hex: string } {
  const initialHex = rgbToHex(clampChromaToSrgbGamut(initialL, chroma, hue))
  if (getContrastRatio(initialHex, surfaceHex) >= minRatio) {
    return { lightness: initialL, hex: initialHex }
  }

  let lo = initialL
  let hi = maxL
  let bestL = maxL
  let bestHex = rgbToHex(clampChromaToSrgbGamut(maxL, chroma, hue))

  for (let i = 0; i < 18; i++) {
    const mid = (lo + hi) / 2
    const candidateHex = rgbToHex(clampChromaToSrgbGamut(mid, chroma, hue))
    if (getContrastRatio(candidateHex, surfaceHex) >= minRatio) {
      bestL = mid
      bestHex = candidateHex
      hi = mid
    } else {
      lo = mid
    }
  }

  return { lightness: bestL, hex: bestHex }
}

export function generateOklchScale(baseHex: string): ColorScale {
  const normalized = normalizeHexColor(baseHex) ?? DEFAULT_THEME_ACCENT_HEX
  const base = oklabToOklch(srgbToOklab(hexToRgb(normalized)))
  // 若用户输入近乎无色的灰阶，保留极低彩度以免色相噪点
  const effectiveChroma = base.c < 0.01 ? base.c : Math.min(0.27, Math.max(0.06, base.c))
  const scale = {} as ColorScale

  for (const shade of PALETTE_SHADES) {
    const target = SHADE_TARGETS[shade]
    const rgb = clampChromaToSrgbGamut(
      target.lightness,
      effectiveChroma * target.chromaFactor,
      base.h
    )
    scale[shade] = rgbToHex(rgb)
  }

  // 色相自适应对比度收敛：确保浅色模式下 500 对 #F8FAFC >= 4.6:1，深色模式下 400 对 #0B1120 >= 6.0:1
  const resolved500 = findMaxLightnessForContrast(
    SHADE_TARGETS[500].lightness,
    0.25,
    effectiveChroma * SHADE_TARGETS[500].chromaFactor,
    base.h,
    '#F8FAFC',
    4.6
  )
  scale[500] = resolved500.hex

  const adjusted600L = Math.min(SHADE_TARGETS[600].lightness, resolved500.lightness - 0.05)
  scale[600] = rgbToHex(clampChromaToSrgbGamut(
    Math.max(0.18, adjusted600L),
    effectiveChroma * SHADE_TARGETS[600].chromaFactor,
    base.h
  ))

  const resolved400 = findMinLightnessForContrast(
    SHADE_TARGETS[400].lightness,
    0.88,
    effectiveChroma * SHADE_TARGETS[400].chromaFactor,
    base.h,
    '#0B1120',
    6.0
  )
  scale[400] = resolved400.hex

  return scale
}

export function getRelativeLuminance(hex: string): number {
  const rgb = hexToRgb(hex)
  return 0.2126 * srgbToLinear(rgb.r)
    + 0.7152 * srgbToLinear(rgb.g)
    + 0.0722 * srgbToLinear(rgb.b)
}

export function getContrastRatio(hexA: string, hexB: string): number {
  const lumA = getRelativeLuminance(hexA)
  const lumB = getRelativeLuminance(hexB)
  const lighter = Math.max(lumA, lumB)
  const darker = Math.min(lumA, lumB)
  return (lighter + 0.05) / (darker + 0.05)
}

// 在动态主题色背景上自动选择符合 WCAG 对比度的前景色
export function getReadableForeground(bgHex: string): string {
  const whiteRatio = getContrastRatio(bgHex, '#FFFFFF')
  const darkRatio = getContrastRatio(bgHex, '#0B1120')
  return whiteRatio >= darkRatio ? '#FFFFFF' : '#0B1120'
}
