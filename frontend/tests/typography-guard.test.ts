import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join, relative, resolve } from 'node:path'
import { describe, expect, it } from 'vitest'

const APP_ROOT = resolve(import.meta.dirname, '../app')
const SUB_12PX_PATTERN = /\btext-\[(\d+(?:\.\d+)?)px\]/g
const ROUNDED_XL_PATTERN = /\brounded-xl\b/g

function collectSourceFiles(dir: string): string[] {
  const results: string[] = []
  for (const entry of readdirSync(dir)) {
    const fullPath = join(dir, entry)
    const stat = statSync(fullPath)
    if (stat.isDirectory()) {
      results.push(...collectSourceFiles(fullPath))
    } else if (/\.(vue|ts|css)$/.test(entry) && !entry.endsWith('.gen.ts')) {
      results.push(fullPath)
    }
  }
  return results
}

describe('中文字号可读性静态护栏（>= 12px）', () => {
  it('frontend/app 下禁止出现小于 12px 的任意字号（如 text-[11px]、text-[10px]）', () => {
    const violations: string[] = []

    for (const file of collectSourceFiles(APP_ROOT)) {
      const content = readFileSync(file, 'utf-8')
      const lines = content.split('\n')
      lines.forEach((line, idx) => {
        SUB_12PX_PATTERN.lastIndex = 0
        let match: RegExpExecArray | null
        while ((match = SUB_12PX_PATTERN.exec(line)) !== null) {
          const px = Number(match[1])
          if (px < 12) {
            violations.push(`${relative(APP_ROOT, file)}:${idx + 1} -> ${match[0]}`)
          }
        }
      })
    }

    expect(violations).toEqual([])
  })

  it('frontend/app 下禁止出现 rounded-xl（统一使用 rounded-lg 或更小圆角）', () => {
    const violations: string[] = []

    for (const file of collectSourceFiles(APP_ROOT)) {
      const content = readFileSync(file, 'utf-8')
      const lines = content.split('\n')
      lines.forEach((line, idx) => {
        ROUNDED_XL_PATTERN.lastIndex = 0
        if (ROUNDED_XL_PATTERN.test(line)) {
          violations.push(`${relative(APP_ROOT, file)}:${idx + 1} -> rounded-xl`)
        }
      })
    }

    expect(violations).toEqual([])
  })
})
