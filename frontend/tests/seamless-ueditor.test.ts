import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
import {
  BUBBLE_TOOLBAR_ITEMS,
  evaluateEditorMarkdownUpdate,
  extractImageFilesFromDataTransfer,
  findTaskReferences,
  resolveFlushedEditorMarkdown,
  shouldSyncExternalMarkdown
} from '../app/utils/editorExtensions'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

describe('UEditor extensions & SWR cursor protection helpers', () => {
  it('detects #number and PREFIX-number task references accurately', () => {
    const refs = findTaskReferences('关联 #42 与 ATLAS-12，忽略 foo#99 和 a1-2，保留 #7')
    expect(refs.map(r => r.key)).toEqual(['#42', 'ATLAS-12', '#7'])
    expect(refs[0]).toEqual({ key: '#42', start: 3, end: 6 })
  })

  it('protects active editor cursor from SWR background updates unless forced or blurred', () => {
    // 内容一致不同步
    expect(shouldSyncExternalMarkdown({
      externalValue: 'hello',
      localValue: 'hello',
      isFocused: false
    })).toBe(false)

    // 正在聚焦编辑时不打断用户光标
    expect(shouldSyncExternalMarkdown({
      externalValue: 'server-updated',
      localValue: 'local-typing',
      isFocused: true
    })).toBe(false)

    // 显式强制同步（如切换任务 / 采用云端版本）允许覆盖
    expect(shouldSyncExternalMarkdown({
      externalValue: 'server-updated',
      localValue: 'local-typing',
      isFocused: true,
      forceSync: true
    })).toBe(true)

    // 未聚焦且内容变化时正常同步
    expect(shouldSyncExternalMarkdown({
      externalValue: 'server-updated',
      localValue: 'old',
      isFocused: false
    })).toBe(true)
  })

  it('extracts only image files from DataTransfer items/files', () => {
    const png = new File(['abc'], 'shot.png', { type: 'image/png' })
    const pdf = new File(['pdf'], 'doc.pdf', { type: 'application/pdf' })

    const dtFromItems = {
      items: [
        { kind: 'file', type: 'image/png', getAsFile: () => png },
        { kind: 'file', type: 'application/pdf', getAsFile: () => pdf },
        { kind: 'string', type: 'text/plain', getAsFile: () => null }
      ],
      files: []
    } as unknown as DataTransfer
    expect(extractImageFilesFromDataTransfer(dtFromItems)).toEqual([png])

    const dtFromFiles = {
      items: [],
      files: [pdf, png]
    } as unknown as DataTransfer
    expect(extractImageFilesFromDataTransfer(dtFromFiles)).toEqual([png])
  })

  it('configures bubble toolbar with marks, link, headings, and lists including taskList', () => {
    const flat = BUBBLE_TOOLBAR_ITEMS.flat()
    const kinds = flat.map(i => ('mark' in i && i.mark ? `mark:${i.mark}` : i.kind))
    expect(kinds).toContain('mark:bold')
    expect(kinds).toContain('mark:italic')
    expect(kinds).toContain('mark:code')
    expect(kinds).toContain('link')
    expect(kinds).toContain('heading')
    expect(kinds).toContain('bulletList')
    expect(kinds).toContain('orderedList')
    expect(kinds).toContain('taskList')
  })

  it('prevents TipTap markdown normalization from creating phantom dirty drafts', () => {
    const raw = '核心目标:\n- item 1'
    const normalized = '核心目标:\n\n- item 1'

    // 1. 打开任务未聚焦时 TipTap 触发规范化空行更新 -> 忽略，不 emit，只记录基线
    const initEval = evaluateEditorMarkdownUpdate({
      nextMarkdown: normalized,
      rawModelValue: raw,
      localMarkdown: raw,
      baselineSerialized: null,
      isFocused: false,
      hasUserEdited: false
    })
    expect(initEval).toEqual({
      ignore: true,
      nextBaselineSerialized: normalized,
      nextHasUserEdited: false,
      emittedValue: null
    })

    // 2. 未聚焦切后台 flush -> 绝不调用 readEditorMarkdown，直接返回原始 modelValue
    let editorReadCount = 0
    const uneditedFlush = resolveFlushedEditorMarkdown({
      sourceMode: false,
      isFocused: false,
      hasUserEdited: false,
      rawModelValue: raw,
      localMarkdown: raw,
      baselineSerialized: normalized,
      readSourceValue: () => raw,
      readEditorMarkdown: () => {
        editorReadCount += 1
        return normalized
      }
    })
    expect(editorReadCount).toBe(0)
    expect(uneditedFlush).toEqual({ value: raw, shouldEmit: false })

    // 3. 聚焦无边界编辑器后轻触未改（输出等于 baselineSerialized）-> 忽略，不标 edited
    const tapEval = evaluateEditorMarkdownUpdate({
      nextMarkdown: normalized,
      rawModelValue: raw,
      localMarkdown: raw,
      baselineSerialized: normalized,
      isFocused: true,
      hasUserEdited: false
    })
    expect(tapEval).toEqual({
      ignore: true,
      nextBaselineSerialized: normalized,
      nextHasUserEdited: false,
      emittedValue: null
    })

    // 4. 聚焦后真实输入文本并切后台 flush -> 正常标 edited 并保留新内容
    const edited = '核心目标:\n\n- item 1\n- item 2'
    const realEditEval = evaluateEditorMarkdownUpdate({
      nextMarkdown: edited,
      rawModelValue: raw,
      localMarkdown: raw,
      baselineSerialized: normalized,
      isFocused: true,
      hasUserEdited: false
    })
    expect(realEditEval).toEqual({
      ignore: false,
      nextBaselineSerialized: normalized,
      nextHasUserEdited: true,
      emittedValue: edited
    })
    const editedFlush = resolveFlushedEditorMarkdown({
      sourceMode: false,
      isFocused: true,
      hasUserEdited: true,
      rawModelValue: raw,
      localMarkdown: edited,
      baselineSerialized: normalized,
      readSourceValue: () => edited,
      readEditorMarkdown: () => edited
    })
    expect(editedFlush).toEqual({ value: edited, shouldEmit: false })

    // 5. 聚焦后输入再删回原样（输出重新等于 baselineSerialized，即使 v-model 已回流为 edited）-> 回退 baselineRaw 并清除 dirty
    const revertedEval = evaluateEditorMarkdownUpdate({
      nextMarkdown: normalized,
      rawModelValue: raw,
      localMarkdown: edited,
      baselineSerialized: normalized,
      isFocused: true,
      hasUserEdited: true
    })
    expect(revertedEval).toEqual({
      ignore: false,
      nextBaselineSerialized: normalized,
      nextHasUserEdited: false,
      emittedValue: raw
    })

    // 6. 模拟空文档 + v-model 回流：输入 'a' 后删回 ''，baselineRaw 仍为 '' 而非 'a'
    const emptyBaselineRaw = ''
    const typedEval = evaluateEditorMarkdownUpdate({
      nextMarkdown: 'a',
      rawModelValue: emptyBaselineRaw,
      localMarkdown: '',
      baselineSerialized: '',
      isFocused: true,
      hasUserEdited: false
    })
    expect(typedEval.emittedValue).toBe('a')
    expect(typedEval.nextHasUserEdited).toBe(true)

    const backspacedEval = evaluateEditorMarkdownUpdate({
      nextMarkdown: '',
      rawModelValue: emptyBaselineRaw,
      localMarkdown: 'a',
      baselineSerialized: '',
      isFocused: true,
      hasUserEdited: true
    })
    expect(backspacedEval).toEqual({
      ignore: false,
      nextBaselineSerialized: '',
      nextHasUserEdited: false,
      emittedValue: ''
    })
  })
})

describe('Seamless UEditor LiveMarkdownEditor integration guards', () => {
  it('mounts UEditor with content-type="markdown", bubble toolbar, taskList, protected image and source toggle', () => {
    const editorSrc = readSource('app/components/LiveMarkdownEditor.vue')
    const extSrc = readSource('app/utils/editorExtensions.ts')

    expect(editorSrc).toContain('content-type="markdown"')
    expect(editorSrc).toContain('layout="bubble"')
    expect(editorSrc).toContain('TaskList')
    expect(editorSrc).toContain('TaskItem')
    expect(editorSrc).toContain('createProtectedImageExtension')
    expect(editorSrc).toContain('createTaskReferenceExtension')
    expect(editorSrc).toContain('handlePaste')
    expect(editorSrc).toContain('handleDrop')
    expect(editorSrc).toContain('shouldSyncExternalMarkdown')
    expect(editorSrc).not.toMatch(/\bfetch\s*\(/)

    expect(extSrc).toContain('isProtectedAttachmentUrl')
    expect(extSrc).toContain('URL.revokeObjectURL')
    expect(extSrc).toContain('data-task-ref')
    expect(extSrc).not.toMatch(/\bfetch\s*\(/)
  })

  it('keeps readonly comment cards on lightweight MarkdownContent', () => {
    const feedSrc = readSource('app/components/TaskActivityFeed.vue')
    expect(feedSrc).toContain('<MarkdownContent')
    expect(feedSrc).toContain('<LiveMarkdownEditor')
    expect(feedSrc).not.toContain('<UEditor')
  })
})
