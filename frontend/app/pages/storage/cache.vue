<script setup lang="ts">
import {
  formatBytes,
  parseScopedRecordKey,
  READONLY_CACHE_STORES,
  type IndexedDbEntrySummary,
  type WebStorageEntrySummary
} from '~/utils/localStorageInspector'
import {
  TASK_DETAIL_MAX_ENTRIES,
  TASK_DETAIL_TTL_MS,
  type OfflineStoreName
} from '~/utils/offlineDb'
import { PERSIST_PREFIX, SESSION_PREFIX } from '~/utils/pagePersistence'
import type { TaskDetail } from '~/types/atlas'

useHead({
  title: '缓存与清理 · 本地存储 · Noa.Atlas'
})

const inspector = useLocalStorageInspector()
const ws = useAtlasWorkspace()
const toast = useToast()

const includePageStates = ref(false)
const clearingReadonly = ref(false)
const clearingAllWorkspaces = ref(false)
const clearingStore = ref<OfflineStoreName | null>(null)
const requestingPersist = ref(false)
const taskDetailsExpanded = ref(false)
const taskDetailQuery = ref('')
const removingTaskId = ref<string | null>(null)
const pwaConfirmOpen = ref(false)
const clearingPwa = ref(false)

const inv = computed(() => inspector.inventory.value)

async function loadInventory() {
  try {
    await inspector.refreshInventory()
  } catch (err) {
    toast.add({
      title: '读取本地缓存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

onMounted(() => {
  void loadInventory()
})

watch(() => ws.activeWorkspace.value?.id, () => {
  void loadInventory()
})

const taskDetailTtlDays = Math.round(TASK_DETAIL_TTL_MS / (24 * 60 * 60 * 1000))

function formatTimestamp(ts: number | null | undefined): string {
  if (!ts || !Number.isFinite(ts)) return '暂无记录'
  return new Date(ts).toLocaleString('zh-CN', {
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit'
  })
}

const quotaPercent = computed(() => {
  const usage = inv.value?.quota.usage
  const quota = inv.value?.quota.quota
  if (typeof usage !== 'number' || typeof quota !== 'number' || quota <= 0) return null
  return Math.min(100, Math.max(0, Math.round((usage / quota) * 100)))
})

const readonlySummary = computed(() => {
  if (!inv.value) return { count: 0, bytes: 0 }
  let count = 0
  let bytes = 0
  for (const store of READONLY_CACHE_STORES) {
    const s = inv.value.stores[store]
    count += s.currentCount
    bytes += s.currentBytes
  }
  return { count, bytes }
})

const currentDraftCount = computed(() => {
  if (!inv.value) return 0
  return (inv.value.currentComposerDraft ? 1 : 0) + inv.value.currentTaskDrafts.length
})

const currentWebPageStateEntries = computed<WebStorageEntrySummary[]>(() => {
  if (!inv.value) return []
  const userId = inv.value.userId
  const workspaceId = inv.value.workspaceId
  if (!userId || !workspaceId) return []

  const allEntries = [...inv.value.localStorageEntries, ...inv.value.sessionStorageEntries]
  return allEntries.filter((entry) => {
    if (entry.category !== 'pageState') return false
    const body = entry.key.startsWith(PERSIST_PREFIX)
      ? entry.key.slice(PERSIST_PREFIX.length)
      : entry.key.startsWith(SESSION_PREFIX)
        ? entry.key.slice(SESSION_PREFIX.length)
        : ''
    if (!body) return false
    const parsed = parseScopedRecordKey(body)
    return Boolean(parsed && parsed.userId === userId && parsed.workspaceId === workspaceId)
  })
})

const pageStatesSummary = computed(() => {
  const idbCount = inv.value?.stores.pageStates.currentCount ?? 0
  const idbBytes = inv.value?.stores.pageStates.currentBytes ?? 0
  const webBytes = currentWebPageStateEntries.value.reduce((sum, item) => sum + item.estimatedBytes, 0)
  return {
    count: idbCount + currentWebPageStateEntries.value.length,
    bytes: idbBytes + webBytes,
    latestUpdatedAt: inv.value?.stores.pageStates.latestUpdatedAt ?? null
  }
})

interface CacheBucketMeta {
  store: OfflineStoreName
  title: string
  description: string
  icon: string
}

const standardBuckets: CacheBucketMeta[] = [
  {
    store: 'metadata',
    title: '工作区元数据',
    description: '工作区成员、项目配置、状态流与标签定义等基础索引。',
    icon: 'i-lucide-sliders-horizontal'
  },
  {
    store: 'taskEntities',
    title: '任务实体缓存',
    description: '列表与看板视图中已加载的任务摘要对象，用于离线或秒开渲染。',
    icon: 'i-lucide-layers'
  },
  {
    store: 'taskQueries',
    title: '任务列表查询缓存',
    description: '不同筛选、排序与分组条件下的任务 ID 列表查询快照。',
    icon: 'i-lucide-list-filter'
  },
  {
    store: 'starMaps',
    title: '星图缓存',
    description: '星图聚焦视图与全局概览的节点坐标、连线与快照状态。',
    icon: 'i-lucide-sparkles'
  }
]

interface CachedTaskDetailRow {
  taskId: string
  displayKey: string
  routeKey: string
  title: string
  lastAccessedAt: number
  estimatedBytes: number
}

function toTaskDetailRow(entry: IndexedDbEntrySummary): CachedTaskDetailRow {
  const detail = (entry.value && typeof entry.value === 'object') ? entry.value as Partial<TaskDetail> : null
  const taskId = detail?.id || entry.localKey
  const displayKey = detail?.displayKey || detail?.shortKey || entry.localKey
  return {
    taskId,
    displayKey,
    routeKey: displayKey || taskId,
    title: detail?.title || '未命名任务',
    lastAccessedAt: entry.lastAccessedAt || entry.updatedAt,
    estimatedBytes: entry.estimatedBytes
  }
}

const currentTaskDetailRows = computed<CachedTaskDetailRow[]>(() => {
  if (!inv.value) return []
  const { userId, workspaceId } = inv.value
  if (!workspaceId) return []
  return inv.value.entriesByStore.taskDetails
    .filter(e => (!userId || e.userId === userId) && e.workspaceId === workspaceId)
    .map(toTaskDetailRow)
    .sort((a, b) => b.lastAccessedAt - a.lastAccessedAt)
})

const filteredTaskDetailRows = computed(() => {
  const q = taskDetailQuery.value.trim().toLowerCase()
  if (!q) return currentTaskDetailRows.value
  return currentTaskDetailRows.value.filter(row =>
    row.title.toLowerCase().includes(q)
    || row.displayKey.toLowerCase().includes(q)
    || row.taskId.toLowerCase().includes(q)
  )
})

const pwaShellBuckets = computed(() => {
  if (!inv.value) return []
  return inv.value.cacheBuckets.filter(b => b.isShell || b.isMeta)
})

const pwaTotalEntryCount = computed(() =>
  pwaShellBuckets.value.reduce((sum, b) => sum + b.entryCount, 0)
)

const otherWorkspacesWithCache = computed(() => {
  if (!inv.value) return []
  return inv.value.otherWorkspaces.filter(w => w.readonlyCacheCount > 0)
})

const otherWorkspaceCacheTotals = computed(() => {
  return otherWorkspacesWithCache.value.reduce(
    (acc, w) => {
      acc.count += w.readonlyCacheCount
      acc.bytes += w.estimatedBytes
      return acc
    },
    { count: 0, bytes: 0 }
  )
})

async function handleRequestPersist() {
  requestingPersist.value = true
  try {
    const granted = await inspector.requestStoragePersistence()
    if (granted === true) {
      toast.add({ title: '已开启持久化存储', color: 'success' })
    } else if (granted === false) {
      toast.add({ title: '浏览器未授予持久化权限', description: '数据仍可正常使用，但空间紧张时可能被浏览器回收。', color: 'warning' })
    } else {
      toast.add({ title: '当前环境不支持持久化申请', color: 'neutral' })
    }
  } finally {
    requestingPersist.value = false
  }
}

async function handleClearReadonlyCurrent() {
  clearingReadonly.value = true
  try {
    const removed = await inspector.clearReadonlyCache({
      scope: 'current',
      includePageStates: includePageStates.value
    })
    toast.add({
      title: '已清除当前工作区只读缓存',
      description: `共清理 ${removed} 条缓存记录；登录态、草稿与待同步队列均已保留。`,
      color: 'success'
    })
  } catch (err) {
    toast.add({
      title: '清理失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    clearingReadonly.value = false
  }
}

async function handleClearAllWorkspacesReadonly() {
  clearingAllWorkspaces.value = true
  try {
    const removed = await inspector.clearReadonlyCache({
      scope: 'all',
      includePageStates: includePageStates.value
    })
    toast.add({
      title: '已清除全部工作区只读缓存',
      description: `共清理 ${removed} 条只读缓存；各工作区的草稿、待同步队列与登录态均已保留。`,
      color: 'success'
    })
  } catch (err) {
    toast.add({
      title: '清理跨工作区缓存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    clearingAllWorkspaces.value = false
  }
}

async function handleClearBucket(store: OfflineStoreName, label: string) {
  clearingStore.value = store
  try {
    let removed = await inspector.clearSingleStore(store, 'current')
    if (store === 'pageStates') {
      for (const entry of currentWebPageStateEntries.value) {
        const ok = await inspector.deleteWebStorageKey(entry.area, entry.key)
        if (ok) removed += 1
      }
    }
    toast.add({
      title: `已清空${label}`,
      description: removed > 0 ? `移除了 ${removed} 条缓存记录。` : '当前没有可清理的记录。',
      color: 'success'
    })
  } catch (err) {
    toast.add({
      title: `清空${label}失败`,
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    clearingStore.value = null
  }
}

async function handleRemoveTaskDetail(row: CachedTaskDetailRow) {
  removingTaskId.value = row.taskId
  try {
    await inspector.removeCachedTaskDetail(row.taskId)
    toast.add({
      title: `已移除 ${row.displayKey} 的详情缓存`,
      description: '仅移除只读详情缓存，未提交草稿与待同步队列不受影响。',
      color: 'neutral'
    })
  } catch (err) {
    toast.add({
      title: '移除任务缓存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    removingTaskId.value = null
  }
}

async function handleConfirmClearPwa() {
  clearingPwa.value = true
  try {
    await inspector.clearPwaShellCacheAndReload()
  } catch (err) {
    clearingPwa.value = false
    pwaConfirmOpen.value = false
    toast.add({
      title: '清除 PWA 静态缓存失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}
</script>

<template>
  <LocalStorageShell title="缓存与清理">
    <template #actions>
      <UButton
        size="sm" color="neutral" variant="outline"
        icon="i-lucide-refresh-cw" label="刷新盘点"
        :loading="inspector.loading.value" @click="loadInventory"
      />
    </template>

    <div v-if="!inv && inspector.loading.value" class="space-y-4">
      <USkeleton class="h-44 w-full rounded-lg" />
      <div class="grid gap-4 md:grid-cols-2">
        <USkeleton v-for="n in 4" :key="n" class="h-36 w-full rounded-lg" />
      </div>
    </div>

    <UAlert
      v-else-if="inspector.error.value && !inv"
      color="error" variant="subtle" icon="i-lucide-alert-circle"
      title="无法读取本地存储盘点" :description="inspector.error.value"
    >
      <template #actions>
        <UButton size="xs" color="error" variant="solid" label="重试" @click="loadInventory" />
      </template>
    </UAlert>

    <div v-else-if="inv" class="space-y-6">
      <!-- 存储概览与一键安全清理 -->
      <UCard>
        <div class="space-y-5">
          <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
            <div class="space-y-2">
              <div class="flex flex-wrap items-center gap-2">
                <h2 class="text-base font-semibold text-default">设备存储与只读缓存概览</h2>
                <UBadge
                  :color="inv.quota.persisted === true ? 'success' : inv.quota.persisted === false ? 'warning' : 'neutral'"
                  variant="subtle" size="sm"
                  :label="inv.quota.persisted === true ? '已开启持久化存储' : inv.quota.persisted === false ? '未开启持久化' : '持久化状态未知'"
                />
                <UButton
                  v-if="inv.quota.persisted === false"
                  size="xs" color="neutral" variant="outline" label="申请持久化"
                  :loading="requestingPersist" @click="handleRequestPersist"
                />
              </div>

              <p class="text-sm text-muted">
                当前工作区只读缓存共
                <span class="font-medium text-default">{{ readonlySummary.count }}</span>
                条，估算占用
                <span class="font-medium text-default">{{ formatBytes(readonlySummary.bytes) }}</span>。
                <template v-if="inv.quota.usage !== null && inv.quota.quota !== null">
                  浏览器总占用 {{ formatBytes(inv.quota.usage) }} / 配额 {{ formatBytes(inv.quota.quota) }}
                  <span v-if="quotaPercent !== null">（{{ quotaPercent }}%）</span>。
                </template>
              </p>

              <div v-if="quotaPercent !== null" class="h-1.5 w-full max-w-md overflow-hidden rounded-full bg-elevated">
                <div class="h-full rounded-full bg-primary transition-all" :style="{ width: `${quotaPercent}%` }" />
              </div>
            </div>

            <div class="flex shrink-0 flex-col items-start gap-2.5 lg:items-end">
              <UButton
                color="primary" size="md" icon="i-lucide-sparkles" label="清除只读缓存"
                :loading="clearingReadonly" @click="handleClearReadonlyCurrent"
              />
              <UCheckbox v-model="includePageStates" label="同时重置列表筛选/滚动等界面临时状态" />
            </div>
          </div>

          <UAlert color="info" variant="subtle" icon="i-lucide-shield-check" title="受保护数据不会被清除">
            <template #description>
              <p class="text-xs leading-relaxed">
                执行「清除只读缓存」仅清理可从服务端重新拉取的离线副本，以下数据将完整保留：
                登录凭据（<code>noa_atlas_refresh_token</code> 等认证密钥）、
                未同步写入队列（{{ inv.currentOutbox.length }} 条）、
                未提交草稿（{{ currentDraftCount }} 份）、
                Share Target 暂存（{{ inv.shareTargetCount }} 项）与主题/预览偏好。
              </p>
            </template>
          </UAlert>
        </div>
      </UCard>

      <!-- 6 大分桶卡片 -->
      <section class="space-y-3">
        <div>
          <h2 class="text-sm font-semibold text-default">分类缓存桶（当前工作区）</h2>
          <p class="mt-0.5 text-xs text-muted">可按需单独清空任意缓存桶，清理后在线状态会自动从服务端重建。</p>
        </div>

        <div class="grid gap-4 md:grid-cols-2">
          <UCard v-for="bucket in standardBuckets" :key="bucket.store">
            <div class="flex h-full flex-col justify-between gap-4">
              <div class="space-y-2">
                <div class="flex items-start justify-between gap-3">
                  <div class="flex items-center gap-2.5">
                    <span class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-elevated text-default">
                      <UIcon :name="bucket.icon" class="size-4" />
                    </span>
                    <div>
                      <h3 class="text-sm font-semibold text-default">{{ bucket.title }}</h3>
                      <p class="text-xs text-muted">{{ bucket.store }}</p>
                    </div>
                  </div>
                  <UButton
                    size="xs" color="neutral" variant="outline" label="清空"
                    :disabled="inv.stores[bucket.store].currentCount === 0"
                    :loading="clearingStore === bucket.store"
                    @click="handleClearBucket(bucket.store, bucket.title)"
                  />
                </div>
                <p class="text-xs text-muted leading-relaxed">{{ bucket.description }}</p>
              </div>

              <div class="flex flex-wrap items-center justify-between gap-2 border-t border-default/60 pt-3 text-xs text-muted">
                <div class="flex items-center gap-3">
                  <span>条数：<strong class="text-default">{{ inv.stores[bucket.store].currentCount }}</strong></span>
                  <span>体积：<strong class="text-default">{{ formatBytes(inv.stores[bucket.store].currentBytes) }}</strong></span>
                </div>
                <span>更新：{{ formatTimestamp(inv.stores[bucket.store].latestUpdatedAt) }}</span>
              </div>
            </div>
          </UCard>

          <!-- 第 5 桶：界面会话状态 -->
          <UCard>
            <div class="flex h-full flex-col justify-between gap-4">
              <div class="space-y-2">
                <div class="flex items-start justify-between gap-3">
                  <div class="flex items-center gap-2.5">
                    <span class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-elevated text-default">
                      <UIcon name="i-lucide-layout-panel-top" class="size-4" />
                    </span>
                    <div>
                      <h3 class="text-sm font-semibold text-default">界面会话状态</h3>
                      <p class="text-xs text-muted">pageStates · 筛选 / 滚动 / 最近路由</p>
                    </div>
                  </div>
                  <UButton
                    size="xs" color="neutral" variant="outline" label="清空"
                    :disabled="pageStatesSummary.count === 0"
                    :loading="clearingStore === 'pageStates'"
                    @click="handleClearBucket('pageStates', '界面会话状态')"
                  />
                </div>
                <p class="text-xs text-muted leading-relaxed">
                  保存列表筛选条件、滚动位置与上次访问路由等临时界面状态；不包含草稿与主题偏好。
                </p>
              </div>

              <div class="flex flex-wrap items-center justify-between gap-2 border-t border-default/60 pt-3 text-xs text-muted">
                <div class="flex items-center gap-3">
                  <span>条数：<strong class="text-default">{{ pageStatesSummary.count }}</strong></span>
                  <span>体积：<strong class="text-default">{{ formatBytes(pageStatesSummary.bytes) }}</strong></span>
                </div>
                <span>更新：{{ formatTimestamp(pageStatesSummary.latestUpdatedAt) }}</span>
              </div>
            </div>
          </UCard>

          <!-- 第 6 桶：任务详情缓存（含 N/200 上限、14 天 TTL、展开抽查） -->
          <UCard class="md:col-span-2">
            <div class="space-y-4">
              <div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                <div class="flex items-start gap-2.5">
                  <span class="flex size-8 shrink-0 items-center justify-center rounded-lg bg-elevated text-default">
                    <UIcon name="i-lucide-file-text" class="size-4" />
                  </span>
                  <div class="space-y-1">
                    <div class="flex flex-wrap items-center gap-2">
                      <h3 class="text-sm font-semibold text-default">任务详情缓存</h3>
                      <UBadge color="neutral" variant="subtle" size="xs" :label="`${inv.stores.taskDetails.currentCount} / ${TASK_DETAIL_MAX_ENTRIES}`" />
                      <UBadge color="neutral" variant="subtle" size="xs" :label="`${taskDetailTtlDays} 天 TTL`" />
                    </div>
                    <p class="text-xs text-muted">
                      最近查看的任务详情正文、评论与关联记录按 LRU 策略保留最多 {{ TASK_DETAIL_MAX_ENTRIES }} 条，超过 {{ taskDetailTtlDays }} 天自动淘汰。
                    </p>
                  </div>
                </div>

                <div class="flex shrink-0 items-center gap-2">
                  <UButton
                    size="xs" color="neutral" variant="soft"
                    :icon="taskDetailsExpanded ? 'i-lucide-chevron-up' : 'i-lucide-chevron-down'"
                    :label="taskDetailsExpanded ? '收起抽查' : `展开抽查 (${currentTaskDetailRows.length})`"
                    @click="taskDetailsExpanded = !taskDetailsExpanded"
                  />
                  <UButton
                    size="xs" color="neutral" variant="outline" label="清空"
                    :disabled="inv.stores.taskDetails.currentCount === 0"
                    :loading="clearingStore === 'taskDetails'"
                    @click="handleClearBucket('taskDetails', '任务详情缓存')"
                  />
                </div>
              </div>

              <div class="flex flex-wrap items-center justify-between gap-2 border-t border-default/60 pt-3 text-xs text-muted">
                <div class="flex items-center gap-3">
                  <span>上限占用：<strong class="text-default">{{ inv.stores.taskDetails.currentCount }} / {{ TASK_DETAIL_MAX_ENTRIES }}</strong></span>
                  <span>体积：<strong class="text-default">{{ formatBytes(inv.stores.taskDetails.currentBytes) }}</strong></span>
                </div>
                <span>更新：{{ formatTimestamp(inv.stores.taskDetails.latestUpdatedAt) }}</span>
              </div>

              <div v-if="taskDetailsExpanded" class="space-y-3 border-t border-default/60 pt-4">
                <div class="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                  <UInput
                    v-model="taskDetailQuery" icon="i-lucide-search" size="sm"
                    placeholder="按任务标题或 Key 搜索已缓存任务..."
                    :ui="{ base: 'text-base sm:text-sm' }" class="w-full sm:max-w-sm"
                  />
                  <span class="text-xs text-muted">显示 {{ filteredTaskDetailRows.length }} / {{ currentTaskDetailRows.length }} 条</span>
                </div>

                <div v-if="filteredTaskDetailRows.length === 0" class="rounded-lg border border-dashed border-default px-4 py-6 text-center text-xs text-muted">
                  {{ currentTaskDetailRows.length === 0 ? '当前工作区暂无已缓存的任务详情。' : '没有匹配该关键字的已缓存任务。' }}
                </div>

                <div v-else class="max-h-80 divide-y divide-default/60 overflow-y-auto rounded-lg border border-default/80">
                  <div
                    v-for="item in filteredTaskDetailRows" :key="item.taskId"
                    class="flex flex-col gap-2 px-3 py-2.5 sm:flex-row sm:items-center sm:justify-between"
                  >
                    <div class="min-w-0 space-y-0.5">
                      <div class="flex items-center gap-2">
                        <UBadge color="neutral" variant="subtle" size="xs" :label="item.displayKey" />
                        <span class="truncate text-sm font-medium text-default">{{ item.title }}</span>
                      </div>
                      <div class="flex flex-wrap items-center gap-3 text-xs text-muted">
                        <span>最近访问：{{ formatTimestamp(item.lastAccessedAt) }}</span>
                        <span>体积：{{ formatBytes(item.estimatedBytes) }}</span>
                      </div>
                    </div>

                    <div class="flex shrink-0 items-center gap-1.5">
                      <UButton
                        size="xs" color="neutral" variant="ghost" icon="i-lucide-external-link" label="打开"
                        :to="`/tasks/${encodeURIComponent(item.routeKey)}`"
                      />
                      <UButton
                        size="xs" color="neutral" variant="ghost" icon="i-lucide-trash-2" label="移除"
                        :loading="removingTaskId === item.taskId" @click="handleRemoveTaskDetail(item)"
                      />
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </UCard>
        </div>
      </section>

      <!-- PWA 静态资源缓存 -->
      <UCard>
        <div class="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
          <div class="space-y-1.5">
            <div class="flex items-center gap-2">
              <UIcon name="i-lucide-globe" class="size-4 text-primary" />
              <h3 class="text-sm font-semibold text-default">PWA 静态资源缓存</h3>
              <UBadge v-if="inv.activeShellCacheName" color="neutral" variant="subtle" size="xs" :label="inv.activeShellCacheName" />
            </div>
            <p class="text-xs text-muted leading-relaxed">
              包含应用外壳与静态资源（<code>noa-atlas-shell-*</code>、<code>noa-atlas-sw-meta</code>），当前共 {{ pwaShellBuckets.length }} 个缓存桶、{{ pwaTotalEntryCount }} 个静态条目。清除后将刷新页面拉取最新静态资源，不影响 IndexedDB 数据。
            </p>
          </div>
          <UButton
            size="sm" color="neutral" variant="outline" icon="i-lucide-rotate-ccw"
            label="清除 PWA 静态缓存并刷新页面" @click="pwaConfirmOpen = true"
          />
        </div>
      </UCard>

      <!-- 跨工作区只读缓存汇总 -->
      <UCard v-if="otherWorkspacesWithCache.length > 0">
        <div class="space-y-4">
          <div class="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <h3 class="text-sm font-semibold text-default">其他工作区只读缓存</h3>
              <p class="mt-0.5 text-xs text-muted">
                当前账号在 {{ otherWorkspacesWithCache.length }} 个其他工作区共有 {{ otherWorkspaceCacheTotals.count }} 条只读缓存（{{ formatBytes(otherWorkspaceCacheTotals.bytes) }}）。一并清除时同样严格保留各工作区的草稿与待同步队列。
              </p>
            </div>
            <UButton
              size="sm" color="neutral" variant="outline" icon="i-lucide-layers-2"
              label="一并清除其他工作区只读缓存" :loading="clearingAllWorkspaces"
              @click="handleClearAllWorkspacesReadonly"
            />
          </div>

          <div class="divide-y divide-default/60 rounded-lg border border-default/80">
            <div
              v-for="item in otherWorkspacesWithCache" :key="item.workspaceId"
              class="flex flex-wrap items-center justify-between gap-2 px-3 py-2.5 text-xs"
            >
              <div class="flex items-center gap-2">
                <span class="font-medium text-default">{{ item.workspaceName }}</span>
                <span class="text-muted">（{{ item.readonlyCacheCount }} 条只读缓存 · {{ formatBytes(item.estimatedBytes) }}）</span>
              </div>
              <div v-if="item.outboxCount > 0 || item.draftCount > 0" class="flex items-center gap-2 text-muted">
                <UBadge v-if="item.outboxCount > 0" color="warning" variant="subtle" size="xs" :label="`保留 ${item.outboxCount} 条待同步`" />
                <UBadge v-if="item.draftCount > 0" color="info" variant="subtle" size="xs" :label="`保留 ${item.draftCount} 份草稿`" />
              </div>
            </div>
          </div>
        </div>
      </UCard>
    </div>

    <UModal v-model:open="pwaConfirmOpen" title="清除 PWA 静态缓存并刷新">
      <template #body>
        <p class="text-sm text-muted leading-relaxed">
          将删除浏览器 CacheStorage 中的 <code>noa-atlas-shell-*</code> 与 <code>noa-atlas-sw-meta</code> 静态外壳缓存并立即刷新页面。
          您的登录凭据、未同步队列、本地草稿与 IndexedDB 数据均不受影响。
        </p>
      </template>
      <template #footer>
        <div class="flex justify-end gap-2">
          <UButton color="neutral" variant="ghost" label="取消" :disabled="clearingPwa" @click="pwaConfirmOpen = false" />
          <UButton color="primary" label="确认清除并刷新" :loading="clearingPwa" @click="handleConfirmClearPwa" />
        </div>
      </template>
    </UModal>
  </LocalStorageShell>
</template>
