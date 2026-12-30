import { describe, expect, it } from 'vitest'
import {
  buildCollapsedDiffRows,
  buildSplitDiffRows,
  computeTextDiff
} from '../app/utils/textDiff'

describe('textDiff', () => {
  it('识别新增空行并标记为仅空白差异', () => {
    const remote = '核心目标:\n- 第一条\n- 第二条'
    const local = '核心目标:\n\n- 第一条\n- 第二条'
    const res = computeTextDiff(remote, local)

    expect(res.hasChanges).toBe(true)
    expect(res.whitespaceOnly).toBe(true)
    expect(res.addedCount).toBe(1)
    expect(res.removedCount).toBe(0)
    expect(res.lines.find(l => l.kind === 'added')?.isBlank).toBe(true)
  })

  it('为修改行生成行内差异分段', () => {
    const remote = '修复移动端按钮尺寸'
    const local = '修复移动端按钮热区与字号尺寸'
    const res = computeTextDiff(remote, local)

    expect(res.hasChanges).toBe(true)
    expect(res.whitespaceOnly).toBe(false)
    expect(res.removedCount).toBe(1)
    expect(res.addedCount).toBe(1)

    const addedLine = res.lines.find(l => l.kind === 'added')
    expect(addedLine?.segments?.some(s => s.changed && s.text.includes('热区'))).toBe(true)
    expect(addedLine?.segments?.some(s => !s.changed && s.text.includes('修复'))).toBe(true)
  })

  it('折叠长段未变更上下文并生成并排行', () => {
    const remote = Array.from({ length: 12 }, (_, i) => `line ${i + 1}`).join('\n')
    const local = Array.from({ length: 12 }, (_, i) => (i === 10 ? 'line 11 changed' : `line ${i + 1}`)).join('\n')
    const res = computeTextDiff(remote, local)
    const rows = buildCollapsedDiffRows(res.lines, 2)

    expect(rows.some(r => r.type === 'collapsed')).toBe(true)
    const split = buildSplitDiffRows(res.lines)
    expect(split.some(r => r.left?.kind === 'added' && r.right?.kind === 'removed')).toBe(true)
  })

  it('识别纯 CRLF 与 LF 换行符差异并标记为仅空白差异', () => {
    const res = computeTextDiff('第一行\r\n第二行', '第一行\n第二行')
    expect(res.hasChanges).toBe(true)
    expect(res.whitespaceOnly).toBe(true)
    expect(res.addedCount).toBe(0)
    expect(res.removedCount).toBe(0)
  })
})
