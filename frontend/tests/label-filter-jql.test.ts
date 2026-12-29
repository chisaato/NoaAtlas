import { describe, expect, it } from 'vitest'
import { buildEffectiveTaskJql, filterTasksByLabelIdsOr } from '../app/utils/labelFilterJql'

describe('labelFilterJql', () => {
  it('returns undefined when both jql and labels are empty', () => {
    expect(buildEffectiveTaskJql('', [])).toBeUndefined()
    expect(buildEffectiveTaskJql('   ', ['  '])).toBeUndefined()
  })

  it('builds single label and OR IN clause with escaping', () => {
    expect(buildEffectiveTaskJql('', ['inbox'])).toBe('label = "inbox"')
    expect(buildEffectiveTaskJql('', ['Bug', 'bug', 'idea'])).toBe('label IN ("Bug", "idea")')
    expect(buildEffectiveTaskJql('', ['a"b\\c'])).toBe('label = "a\\"b\\\\c"')
  })

  it('combines user jql and label filter with AND', () => {
    expect(buildEffectiveTaskJql('priority = High', ['bug', 'urgent']))
      .toBe('(priority = High) AND (label IN ("bug", "urgent"))')
    expect(buildEffectiveTaskJql('category != Closed', [])).toBe('category != Closed')
  })

  it('filters local cached tasks using OR semantics', () => {
    const items = [
      { id: '1', labels: [{ id: 'a' }] },
      { id: '2', labels: [{ id: 'b' }] },
      { id: '3', labels: [{ id: 'c' }] },
      { id: '4', labels: [] }
    ]
    expect(filterTasksByLabelIdsOr(items, []).map(i => i.id)).toEqual(['1', '2', '3', '4'])
    expect(filterTasksByLabelIdsOr(items, ['a', 'c']).map(i => i.id)).toEqual(['1', '3'])
  })
})
