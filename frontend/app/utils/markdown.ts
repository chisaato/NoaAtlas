import { isSafeMarkdownUrl } from './attachments'

export interface InlineSegment {
  kind: 'text' | 'bold' | 'code' | 'taskRef' | 'image' | 'link'
  text: string
  refKey?: string
  url?: string
}

export interface ParsedBlock {
  type: 'h1' | 'h2' | 'h3' | 'task' | 'bullet' | 'quote' | 'code' | 'hr' | 'p'
  lineIndex: number
  checked?: boolean
  text: string
  segments: InlineSegment[]
}

export function parseInlineSegments(text: string): InlineSegment[] {
  const segments: InlineSegment[] = []
  const pattern = /(!\[([^\]]*)\]\(([^)\s]+)\)|\[([^\]]+)\]\(([^)\s]+)\)|\*\*[^*]+\*\*|`[^`]+`|(?:^|(?<=\s))(?:#\d+|[A-Z]{2,12}-\d+)(?=\b))/g
  let lastIdx = 0
  let match: RegExpExecArray | null

  while ((match = pattern.exec(text)) !== null) {
    if (match.index > lastIdx) {
      segments.push({ kind: 'text', text: text.slice(lastIdx, match.index) })
    }
    const token = match[0]
    if (match[2] !== undefined && match[3] !== undefined) {
      if (isSafeMarkdownUrl(match[3])) {
        segments.push({ kind: 'image', text: match[2], url: match[3] })
      } else {
        segments.push({ kind: 'text', text: token })
      }
    } else if (match[4] !== undefined && match[5] !== undefined) {
      if (isSafeMarkdownUrl(match[5])) {
        segments.push({ kind: 'link', text: match[4], url: match[5] })
      } else {
        segments.push({ kind: 'text', text: token })
      }
    } else if (token.startsWith('**') && token.endsWith('**')) {
      segments.push({ kind: 'bold', text: token.slice(2, -2) })
    } else if (token.startsWith('`') && token.endsWith('`')) {
      segments.push({ kind: 'code', text: token.slice(1, -1) })
    } else {
      segments.push({ kind: 'taskRef', text: token, refKey: token })
    }
    lastIdx = match.index + token.length
  }

  if (lastIdx < text.length) {
    segments.push({ kind: 'text', text: text.slice(lastIdx) })
  }

  return segments
}

export function parseMarkdownBlocks(raw: string | null | undefined): ParsedBlock[] {
  const lines = (raw || '').split('\n')
  const result: ParsedBlock[] = []
  let inCode = false
  let codeLines: string[] = []
  let codeStart = 0

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i] ?? ''
    if (line.trim().startsWith('```')) {
      if (!inCode) {
        inCode = true
        codeStart = i
        codeLines = []
      } else {
        inCode = false
        result.push({
          type: 'code',
          lineIndex: codeStart,
          text: codeLines.join('\n'),
          segments: []
        })
      }
      continue
    }

    if (inCode) {
      codeLines.push(line)
      continue
    }

    if (/^---+$/.test(line.trim())) {
      result.push({ type: 'hr', lineIndex: i, text: '', segments: [] })
    } else if (line.startsWith('### ')) {
      const text = line.slice(4)
      result.push({ type: 'h3', lineIndex: i, text, segments: parseInlineSegments(text) })
    } else if (line.startsWith('## ')) {
      const text = line.slice(3)
      result.push({ type: 'h2', lineIndex: i, text, segments: parseInlineSegments(text) })
    } else if (line.startsWith('# ')) {
      const text = line.slice(2)
      result.push({ type: 'h1', lineIndex: i, text, segments: parseInlineSegments(text) })
    } else if (/^- \[( |x|X)\] /.test(line)) {
      const checked = line[3]?.toLowerCase() === 'x'
      const text = line.slice(6)
      result.push({ type: 'task', lineIndex: i, checked, text, segments: parseInlineSegments(text) })
    } else if (line.startsWith('- ') || line.startsWith('* ')) {
      const text = line.slice(2)
      result.push({ type: 'bullet', lineIndex: i, text, segments: parseInlineSegments(text) })
    } else if (line.startsWith('> ')) {
      const text = line.slice(2)
      result.push({ type: 'quote', lineIndex: i, text, segments: parseInlineSegments(text) })
    } else {
      result.push({ type: 'p', lineIndex: i, text: line, segments: parseInlineSegments(line) })
    }
  }

  if (inCode && codeLines.length > 0) {
    result.push({ type: 'code', lineIndex: codeStart, text: codeLines.join('\n'), segments: [] })
  }

  return result
}
