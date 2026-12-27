import { describe, expect, it } from 'vitest'
import {
  isComposerDraftNonEmpty,
  mergeTaskDetailWithDraft
} from '../app/utils/pagePersistence'
import { COMPOSER_NONE_VALUE } from '../app/utils/taskComposer'

describe('pagePersistence helpers', () => {
  it('detects non-empty composer drafts accurately', () => {
    expect(isComposerDraftNonEmpty({
      title: '   ',
      descriptionMd: '',
      projectId: 'p1',
      priority: 'Medium',
      cycleId: COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      continuousAdd: false
    })).toBe(false)

    expect(isComposerDraftNonEmpty({
      title: '离线草稿标题',
      descriptionMd: '',
      projectId: 'p1',
      priority: 'Medium',
      cycleId: COMPOSER_NONE_VALUE,
      emoji: COMPOSER_NONE_VALUE,
      continuousAdd: false
    })).toBe(true)

    expect(isComposerDraftNonEmpty({
      title: '',
      descriptionMd: '正文内容'
    })).toBe(true)
  })

  it('protects dirty task detail fields from being overwritten by SWR updates', () => {
    const serverTask = {
      title: '服务端新标题',
      descriptionMd: '服务端新正文'
    }

    const merged = mergeTaskDetailWithDraft(serverTask, {
      title: '本地编辑中标题',
      descriptionMd: '旧正文',
      comment: '未发评论',
      childTitle: '子任务草稿',
      dirtyFields: ['title', 'comment', 'childTitle'],
      updatedAt: Date.now()
    })

    // dirty 的标题、评论与子任务必须保留本地草稿
    expect(merged.title).toBe('本地编辑中标题')
    expect(merged.comment).toBe('未发评论')
    expect(merged.childTitle).toBe('子任务草稿')
    // 非 dirty 的正文同步服务端最新值
    expect(merged.descriptionMd).toBe('服务端新正文')
  })

  it('syncs all fields from server when no draft is dirty', () => {
    const merged = mergeTaskDetailWithDraft(
      { title: '云端标题', descriptionMd: '云端正文' },
      null
    )
    expect(merged).toEqual({
      title: '云端标题',
      descriptionMd: '云端正文',
      comment: '',
      childTitle: '',
      dirtyFields: []
    })
  })
})
