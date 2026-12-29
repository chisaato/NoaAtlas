function escapeJqlString(value: string): string {
  return value.replace(/\\/g, '\\\\').replace(/"/g, '\\"')
}

/**
 * 合成工作台实际发送的 JQL：选中的多个标签按 OR 组合，并与用户手写/视图 JQL 按 AND 叠加。
 * 不会修改 userJql 原值，从而避免污染快捷筛选与视图状态。
 */
export function buildEffectiveTaskJql(userJql: string, labelNames: string[]): string | undefined {
  const seen = new Set<string>()
  const uniqueNames: string[] = []
  for (const raw of labelNames) {
    const trimmed = raw.trim()
    if (!trimmed) continue
    const key = trimmed.toLowerCase()
    if (seen.has(key)) continue
    seen.add(key)
    uniqueNames.push(trimmed)
  }

  let labelExpr = ''
  if (uniqueNames.length === 1) {
    labelExpr = `label = "${escapeJqlString(uniqueNames[0]!)}"`
  } else if (uniqueNames.length > 1) {
    labelExpr = `label IN (${uniqueNames.map(name => `"${escapeJqlString(name)}"`).join(', ')})`
  }

  const base = userJql.trim()
  if (base && labelExpr) {
    return `(${base}) AND (${labelExpr})`
  }
  return base || labelExpr || undefined
}

export function filterTasksByLabelIdsOr<T extends { labels?: Array<{ id: string }> | null }>(
  items: T[],
  selectedLabelIds: string[]
): T[] {
  if (selectedLabelIds.length === 0) return items
  const idSet = new Set(selectedLabelIds)
  return items.filter(item =>
    Array.isArray(item.labels) && item.labels.some(label => idSet.has(label.id))
  )
}
