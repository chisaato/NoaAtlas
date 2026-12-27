import { readStorageJson, writeStorageJson } from '~/utils/storage'
import {
  DEFAULT_THEME_ACCENT_HEX,
  PALETTE_SHADES,
  THEME_ACCENT_PRESETS,
  generateOklchScale,
  normalizeHexColor,
  type ColorScale
} from '~/utils/themePalette'

interface StoredThemeAccent {
  hex?: string
  presetId?: string | null
}

const STORAGE_KEY = 'noa_atlas_theme_accent'

function findPresetIdByHex(hex: string): string | null {
  const upper = hex.toUpperCase()
  return THEME_ACCENT_PRESETS.find(p => p.hex.toUpperCase() === upper)?.id ?? null
}

function readStoredAccentHex(): string {
  const parsed = readStorageJson<StoredThemeAccent>(STORAGE_KEY)
  return normalizeHexColor(parsed?.hex) ?? DEFAULT_THEME_ACCENT_HEX
}

export function applyThemeAccentToDocument(hex: string): ColorScale {
  const scale = generateOklchScale(hex)
  if (typeof document !== 'undefined') {
    const root = document.documentElement
    for (const shade of PALETTE_SHADES) {
      root.style.setProperty(`--ui-color-primary-${shade}`, scale[shade])
    }
  }
  return scale
}

export function useThemeAccent() {
  const accentHex = useState<string>('atlas-theme-accent-hex', () => DEFAULT_THEME_ACCENT_HEX)
  const hydrated = useState<boolean>('atlas-theme-accent-hydrated', () => false)

  const accentPresetId = computed<string | null>(() => findPresetIdByHex(accentHex.value))
  const scale = computed<ColorScale>(() => generateOklchScale(accentHex.value))

  function initThemeAccent() {
    if (typeof window === 'undefined') return
    if (!hydrated.value) {
      accentHex.value = readStoredAccentHex()
      hydrated.value = true
    }
    applyThemeAccentToDocument(accentHex.value)
  }

  function setAccentHex(rawHex: string): boolean {
    const normalized = normalizeHexColor(rawHex)
    if (!normalized) return false
    accentHex.value = normalized
    writeStorageJson(STORAGE_KEY, { hex: normalized })
    applyThemeAccentToDocument(normalized)
    return true
  }

  function selectPreset(presetId: string) {
    const found = THEME_ACCENT_PRESETS.find(p => p.id === presetId)
    if (!found) return
    setAccentHex(found.hex)
  }

  function resetToDefault() {
    setAccentHex(DEFAULT_THEME_ACCENT_HEX)
  }

  return {
    accentHex,
    accentPresetId,
    scale,
    initThemeAccent,
    setAccentHex,
    selectPreset,
    resetToDefault
  }
}
