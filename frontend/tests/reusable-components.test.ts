import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { describe, expect, it } from 'vitest'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

function collectVueFiles(dir: string): string[] {
  const results: string[] = []
  for (const entry of readdirSync(dir)) {
    const full = join(dir, entry)
    if (statSync(full).isDirectory()) {
      results.push(...collectVueFiles(full))
    } else if (entry.endsWith('.vue')) {
      results.push(full)
    }
  }
  return results
}

describe('Slot Markdown editor, dark layering, unified micro-radius & reusable components', () => {
  it('LiveMarkdownEditor uses solid border, rounded-lg, all 3 variants & slots, and preserves offline upload feedback', () => {
    const src = readSource('app/components/LiveMarkdownEditor.vue')

    expect(src).toContain("variant?: 'default' | 'document' | 'compact'")
    expect(src).toContain('name="actions-left"')
    expect(src).toContain('name="actions-right"')
    expect(src).toContain('rounded-lg')
    expect(src).toContain('rounded-t-lg')
    expect(src).toContain('focus-within:border-primary/60')
    expect(src).toContain('<UEditor')
    expect(src).toContain('<UEditorToolbar')
    expect(src).toContain('watch(sourceMode')
    expect(src).not.toContain('ring-1 ring-primary')
    expect(src).not.toContain('rounded-2xl')
    // uploadAndInsert 必须保留离线与本地任务提示，不被 uploadDisabled 抢先短路
    const offlineIdx = src.indexOf('!navigator.onLine')
    const disabledIdx = src.indexOf('if (props.uploadDisabled)')
    expect(offlineIdx).toBeGreaterThan(-1)
    expect(disabledIdx).toBeGreaterThan(offlineIdx)
  })

  it('Dark theme defines four distinct surface layers and matching theme-color', () => {
    const css = readSource('app/assets/css/main.css')
    const nuxtConfig = readSource('nuxt.config.ts')

    expect(css).toContain('--ui-bg: #111520;')
    expect(css).toContain('--ui-bg-muted: #171d2c;')
    expect(css).toContain('--ui-bg-elevated: #1e263a;')
    expect(css).toContain('--ui-bg-accented: #28334d;')
    expect(nuxtConfig).toContain("content: '#111520'")
  })

  it('Frontend uses unified micro-radius without leftover rounded-xl or rounded-2xl', () => {
    const vueFiles = collectVueFiles(resolve(process.cwd(), 'app'))
    const offenders = vueFiles.filter((file) => {
      const content = readFileSync(file, 'utf8')
      return /\brounded-(?:xl|2xl)\b/.test(content)
    })

    expect(offenders).toEqual([])
  })

  it('TaskActivityFeed reuses LiveMarkdownEditor compact variant and CoAuthorBadge', () => {
    const src = readSource('app/components/TaskActivityFeed.vue')

    expect(src).toContain('<LiveMarkdownEditor')
    expect(src).toContain('variant="compact"')
    expect(src).toContain('#actions-right')
    expect(src).toContain('<CoAuthorBadge')
    expect(src).toContain('rounded-lg border border-default')
    expect(src).not.toContain('rounded-2xl')
    expect(src).not.toContain('ring-1 ring-default')
  })

  it('MarkdownContent delegates inline segments to MarkdownInlineSegments', () => {
    const src = readSource('app/components/MarkdownContent.vue')
    const inlineCount = (src.match(/<MarkdownInlineSegments/g) || []).length

    expect(inlineCount).toBe(6)
    expect(src).not.toContain("v-else-if=\"seg.kind === 'taskRef'\"")
  })

  it('TaskPriorityIcon and TaskDetailRelations reuse metadata mappings cleanly', () => {
    const listSrc = readSource('app/components/TaskListView.vue')
    const detailSrc = readSource('app/components/TaskDetailView.vue')
    const mobilePillsSrc = readSource('app/components/TaskDetailMobilePills.vue')
    const sidebarSrc = readSource('app/components/TaskDetailSidebar.vue')
    const prioritySrc = readSource('app/components/TaskPriorityIcon.vue')
    const relationsSrc = readSource('app/components/TaskDetailRelations.vue')

    expect(listSrc).toContain('<TaskPriorityIcon')
    expect((mobilePillsSrc.match(/<TaskPriorityIcon/g) || []).length).toBeGreaterThanOrEqual(2)
    expect((sidebarSrc.match(/<TaskPriorityIcon/g) || []).length).toBeGreaterThanOrEqual(2)
    expect(detailSrc).toContain('<TaskDetailMobilePills')
    expect(detailSrc).toContain('<TaskDetailSidebar')
    expect(prioritySrc).toContain('PRIORITY_META[props.priority].color')
    expect(relationsSrc).toContain('const displayLinks = computed')
    expect(relationsSrc).toContain('v-if="hasRelationsContent"')
  })
})
