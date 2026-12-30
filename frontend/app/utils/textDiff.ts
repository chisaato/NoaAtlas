export type DiffLineKind = 'context' | 'added' | 'removed'

export interface InlineDiffSegment {
  text: string
  changed: boolean
}

export interface DiffLine {
  kind: DiffLineKind
  text: string
  oldLineNumber: number | null
  newLineNumber: number | null
  isBlank: boolean
  segments?: InlineDiffSegment[]
}

export interface DiffHunkCollapsed {
  type: 'collapsed'
  id: string
  count: number
  lines: DiffLine[]
}

export interface DiffHunkLine {
  type: 'line'
  line: DiffLine
}

export type DiffDisplayRow = DiffHunkLine | DiffHunkCollapsed

export interface SplitDiffRow {
  left: DiffLine | null
  right: DiffLine | null
}

export interface TextDiffResult {
  lines: DiffLine[]
  addedCount: number
  removedCount: number
  whitespaceOnly: boolean
  hasChanges: boolean
}

const MAX_LCS_CELLS = 400_000

function normalizeLines(text: string): string[] {
  if (!text) return []
  return text.replace(/\r\n/g, '\n').split('\n')
}

function tokenizeInline(text: string): string[] {
  // 按空白、标点、CJK 字符与英文词切分，兼顾中英文行内高亮可读性
  const matches = text.match(/(\s+|[\u4e00-\u9fff]|[A-Za-z0-9_]+|[^\s\u4e00-\u9fffA-Za-z0-9_]+)/g)
  return matches ?? []
}

function mergeSegments(segments: InlineDiffSegment[]): InlineDiffSegment[] {
  const merged: InlineDiffSegment[] = []
  for (const seg of segments) {
    if (!seg.text) continue
    const prev = merged[merged.length - 1]
    if (prev && prev.changed === seg.changed) {
      prev.text += seg.text
    } else {
      merged.push({ ...seg })
    }
  }
  return merged
}

export function computeInlineDiff(oldText: string, newText: string): {
  oldSegments: InlineDiffSegment[]
  newSegments: InlineDiffSegment[]
} {
  const a = tokenizeInline(oldText)
  const b = tokenizeInline(newText)

  if (a.length * b.length > 60_000) {
    return {
      oldSegments: oldText ? [{ text: oldText, changed: true }] : [],
      newSegments: newText ? [{ text: newText, changed: true }] : []
    }
  }

  const m = a.length
  const n = b.length
  const dp = new Uint16Array((m + 1) * (n + 1))

  for (let i = m - 1; i >= 0; i -= 1) {
    const row = i * (n + 1)
    const nextRow = (i + 1) * (n + 1)
    for (let j = n - 1; j >= 0; j -= 1) {
      if (a[i] === b[j]) {
        dp[row + j] = dp[nextRow + j + 1]! + 1
      } else {
        const down = dp[nextRow + j]!
        const right = dp[row + j + 1]!
        dp[row + j] = down >= right ? down : right
      }
    }
  }

  const oldSegs: InlineDiffSegment[] = []
  const newSegs: InlineDiffSegment[] = []
  let i = 0
  let j = 0

  while (i < m && j < n) {
    if (a[i] === b[j]) {
      oldSegs.push({ text: a[i]!, changed: false })
      newSegs.push({ text: b[j]!, changed: false })
      i += 1
      j += 1
    } else if (dp[(i + 1) * (n + 1) + j]! >= dp[i * (n + 1) + j + 1]!) {
      oldSegs.push({ text: a[i]!, changed: true })
      i += 1
    } else {
      newSegs.push({ text: b[j]!, changed: true })
      j += 1
    }
  }

  while (i < m) {
    oldSegs.push({ text: a[i]!, changed: true })
    i += 1
  }
  while (j < n) {
    newSegs.push({ text: b[j]!, changed: true })
    j += 1
  }

  return {
    oldSegments: mergeSegments(oldSegs),
    newSegments: mergeSegments(newSegs)
  }
}

export function computeTextDiff(remoteText: string, localText: string): TextDiffResult {
  const oldLines = normalizeLines(remoteText)
  const newLines = normalizeLines(localText)

  if (remoteText === localText) {
    return {
      lines: oldLines.map((text, idx) => ({
        kind: 'context',
        text,
        oldLineNumber: idx + 1,
        newLineNumber: idx + 1,
        isBlank: text.trim().length === 0
      })),
      addedCount: 0,
      removedCount: 0,
      whitespaceOnly: false,
      hasChanges: false
    }
  }

  // 纯 CRLF/LF 换行符差异：规范化后逐行一致，仍标记 whitespaceOnly 避免与卡片"有差异"徽章矛盾
  if (oldLines.length === newLines.length && oldLines.every((line, idx) => line === newLines[idx])) {
    return {
      lines: oldLines.map((text, idx) => ({
        kind: 'context',
        text,
        oldLineNumber: idx + 1,
        newLineNumber: idx + 1,
        isBlank: text.trim().length === 0
      })),
      addedCount: 0,
      removedCount: 0,
      whitespaceOnly: true,
      hasChanges: true
    }
  }

  // 先剥离首尾公共前缀/后缀，大幅缩小 LCS 矩阵
  let prefixLen = 0
  while (
    prefixLen < oldLines.length
    && prefixLen < newLines.length
    && oldLines[prefixLen] === newLines[prefixLen]
  ) {
    prefixLen += 1
  }

  let suffixLen = 0
  while (
    suffixLen < oldLines.length - prefixLen
    && suffixLen < newLines.length - prefixLen
    && oldLines[oldLines.length - 1 - suffixLen] === newLines[newLines.length - 1 - suffixLen]
  ) {
    suffixLen += 1
  }

  const midOld = oldLines.slice(prefixLen, oldLines.length - suffixLen)
  const midNew = newLines.slice(prefixLen, newLines.length - suffixLen)

  const lines: DiffLine[] = []
  for (let k = 0; k < prefixLen; k += 1) {
    const text = oldLines[k]!
    lines.push({
      kind: 'context',
      text,
      oldLineNumber: k + 1,
      newLineNumber: k + 1,
      isBlank: text.trim().length === 0
    })
  }

  const m = midOld.length
  const n = midNew.length
  let oldNum = prefixLen + 1
  let newNum = prefixLen + 1

  if (m * n <= MAX_LCS_CELLS) {
    const dp = new Uint32Array((m + 1) * (n + 1))
    for (let i = m - 1; i >= 0; i -= 1) {
      const row = i * (n + 1)
      const nextRow = (i + 1) * (n + 1)
      for (let j = n - 1; j >= 0; j -= 1) {
        if (midOld[i] === midNew[j]) {
          dp[row + j] = dp[nextRow + j + 1]! + 1
        } else {
          const down = dp[nextRow + j]!
          const right = dp[row + j + 1]!
          dp[row + j] = down >= right ? down : right
        }
      }
    }

    let i = 0
    let j = 0
    while (i < m && j < n) {
      if (midOld[i] === midNew[j]) {
        const text = midOld[i]!
        lines.push({
          kind: 'context',
          text,
          oldLineNumber: oldNum,
          newLineNumber: newNum,
          isBlank: text.trim().length === 0
        })
        oldNum += 1
        newNum += 1
        i += 1
        j += 1
      } else if (dp[(i + 1) * (n + 1) + j]! >= dp[i * (n + 1) + j + 1]!) {
        const text = midOld[i]!
        lines.push({
          kind: 'removed',
          text,
          oldLineNumber: oldNum,
          newLineNumber: null,
          isBlank: text.trim().length === 0
        })
        oldNum += 1
        i += 1
      } else {
        const text = midNew[j]!
        lines.push({
          kind: 'added',
          text,
          oldLineNumber: null,
          newLineNumber: newNum,
          isBlank: text.trim().length === 0
        })
        newNum += 1
        j += 1
      }
    }

    while (i < m) {
      const text = midOld[i]!
      lines.push({
        kind: 'removed',
        text,
        oldLineNumber: oldNum,
        newLineNumber: null,
        isBlank: text.trim().length === 0
      })
      oldNum += 1
      i += 1
    }
    while (j < n) {
      const text = midNew[j]!
      lines.push({
        kind: 'added',
        text,
        oldLineNumber: null,
        newLineNumber: newNum,
        isBlank: text.trim().length === 0
      })
      newNum += 1
      j += 1
    }
  } else {
    // 超大文本降级：直接输出中间变更段避免内存峰值
    for (const text of midOld) {
      lines.push({
        kind: 'removed',
        text,
        oldLineNumber: oldNum,
        newLineNumber: null,
        isBlank: text.trim().length === 0
      })
      oldNum += 1
    }
    for (const text of midNew) {
      lines.push({
        kind: 'added',
        text,
        oldLineNumber: null,
        newLineNumber: newNum,
        isBlank: text.trim().length === 0
      })
      newNum += 1
    }
  }

  for (let k = oldLines.length - suffixLen; k < oldLines.length; k += 1) {
    const text = oldLines[k]!
    lines.push({
      kind: 'context',
      text,
      oldLineNumber: oldNum,
      newLineNumber: newNum,
      isBlank: text.trim().length === 0
    })
    oldNum += 1
    newNum += 1
  }

  // 对成对相邻的 removed + added 块补充行内词级高亮
  let idx = 0
  while (idx < lines.length) {
    if (lines[idx]!.kind !== 'removed') {
      idx += 1
      continue
    }
    const remStart = idx
    while (idx < lines.length && lines[idx]!.kind === 'removed') idx += 1
    const addStart = idx
    while (idx < lines.length && lines[idx]!.kind === 'added') idx += 1
    const pairCount = Math.min(addStart - remStart, idx - addStart)
    for (let p = 0; p < pairCount; p += 1) {
      const remLine = lines[remStart + p]!
      const addLine = lines[addStart + p]!
      if (!remLine.isBlank && !addLine.isBlank) {
        const inline = computeInlineDiff(remLine.text, addLine.text)
        remLine.segments = inline.oldSegments
        addLine.segments = inline.newSegments
      }
    }
  }

  let addedCount = 0
  let removedCount = 0
  for (const line of lines) {
    if (line.kind === 'added') addedCount += 1
    else if (line.kind === 'removed') removedCount += 1
  }

  const hasChanges = addedCount > 0 || removedCount > 0
  const whitespaceOnly = hasChanges
    && remoteText.replace(/\s+/g, '') === localText.replace(/\s+/g, '')

  return {
    lines,
    addedCount,
    removedCount,
    whitespaceOnly,
    hasChanges
  }
}

export function buildCollapsedDiffRows(
  lines: DiffLine[],
  contextRadius = 2
): DiffDisplayRow[] {
  const hasChange = lines.some(l => l.kind !== 'context')
  if (!hasChange) {
    if (lines.length <= contextRadius * 2 + 2) {
      return lines.map(line => ({ type: 'line', line }))
    }
    const head = lines.slice(0, contextRadius)
    const middle = lines.slice(contextRadius, lines.length - contextRadius)
    const tail = lines.slice(lines.length - contextRadius)
    return [
      ...head.map(line => ({ type: 'line' as const, line })),
      { type: 'collapsed', id: `c-0-${middle.length}`, count: middle.length, lines: middle },
      ...tail.map(line => ({ type: 'line' as const, line }))
    ]
  }

  const visible = new Array<boolean>(lines.length).fill(false)
  for (let i = 0; i < lines.length; i += 1) {
    if (lines[i]!.kind !== 'context') {
      const start = Math.max(0, i - contextRadius)
      const end = Math.min(lines.length - 1, i + contextRadius)
      for (let k = start; k <= end; k += 1) {
        visible[k] = true
      }
    }
  }

  const rows: DiffDisplayRow[] = []
  let i = 0
  while (i < lines.length) {
    if (visible[i]) {
      rows.push({ type: 'line', line: lines[i]! })
      i += 1
      continue
    }
    const start = i
    while (i < lines.length && !visible[i]) i += 1
    const hidden = lines.slice(start, i)
    if (hidden.length <= 2) {
      for (const line of hidden) {
        rows.push({ type: 'line', line })
      }
    } else {
      rows.push({
        type: 'collapsed',
        id: `c-${start}-${i}`,
        count: hidden.length,
        lines: hidden
      })
    }
  }

  return rows
}

export function buildSplitDiffRows(lines: DiffLine[]): SplitDiffRow[] {
  const rows: SplitDiffRow[] = []
  let i = 0
  while (i < lines.length) {
    const line = lines[i]!
    if (line.kind === 'context') {
      rows.push({ left: line, right: line })
      i += 1
      continue
    }
    const removed: DiffLine[] = []
    const added: DiffLine[] = []
    while (i < lines.length && lines[i]!.kind === 'removed') {
      removed.push(lines[i]!)
      i += 1
    }
    while (i < lines.length && lines[i]!.kind === 'added') {
      added.push(lines[i]!)
      i += 1
    }
    const max = Math.max(removed.length, added.length)
    for (let k = 0; k < max; k += 1) {
      rows.push({
        left: added[k] ?? null,
        right: removed[k] ?? null
      })
    }
  }
  return rows
}
