import { describe, expect, it } from 'vitest'
import {
  computeScaledDimensions,
  isBackendSupportedImageMime,
  replaceFileExtension
} from '../app/utils/imageCompression'
import { matchTaskAutocompleteTrigger } from '../app/utils/taskAutocompleteExtension'

describe('imageCompression helpers', () => {
  it('recognizes backend supported image MIME types', () => {
    expect(isBackendSupportedImageMime('image/png')).toBe(true)
    expect(isBackendSupportedImageMime('image/jpeg')).toBe(true)
    expect(isBackendSupportedImageMime('image/webp')).toBe(true)
    expect(isBackendSupportedImageMime('image/gif')).toBe(true)
    expect(isBackendSupportedImageMime('image/heic')).toBe(false)
    expect(isBackendSupportedImageMime('image/avif')).toBe(false)
  })

  it('scales oversized dimensions proportionally while preserving small images', () => {
    expect(computeScaledDimensions(1200, 800, 2048)).toEqual({ width: 1200, height: 800, scaled: false })
    expect(computeScaledDimensions(4096, 2048, 2048)).toEqual({ width: 2048, height: 1024, scaled: true })
    expect(computeScaledDimensions(1000, 4000, 2048)).toEqual({ width: 512, height: 2048, scaled: true })
  })

  it('replaces file extension cleanly', () => {
    expect(replaceFileExtension('IMG_001.HEIC', '.jpg')).toBe('IMG_001.jpg')
    expect(replaceFileExtension('screenshot', 'webp')).toBe('screenshot.webp')
  })
})

describe('taskAutocomplete trigger matcher', () => {
  it('matches # triggers after start or whitespace', () => {
    expect(matchTaskAutocompleteTrigger('#')).toEqual({ query: '', matchLength: 1 })
    expect(matchTaskAutocompleteTrigger('参考 #134')).toEqual({ query: '134', matchLength: 4 })
    expect(matchTaskAutocompleteTrigger('see #ATLAS-8')).toEqual({ query: 'ATLAS-8', matchLength: 8 })
  })

  it('ignores markdown headings and mid-word hashes', () => {
    expect(matchTaskAutocompleteTrigger('# ')).toBeNull()
    expect(matchTaskAutocompleteTrigger('## 标题')).toBeNull()
    expect(matchTaskAutocompleteTrigger('https://example.com#sec')).toBeNull()
  })
})
