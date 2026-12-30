<script setup lang="ts">
import {
  formatBytes,
  type CacheStorageBucketSummary,
  type IndexedDbEntrySummary,
  type WebStorageEntrySummary
} from '~/utils/localStorageInspector'
import { OFFLINE_STORES, type OfflineStoreName } from '~/utils/offlineDb'
import { STORAGE_PATH } from '~/utils/settingsNav'
import {
  applyStorageSnapshotImport,
  buildStorageSnapshot,
  inspectStorageSnapshot,
  type SnapshotImportMode,
  type SnapshotImportResult,
  type SnapshotInspectResult,
  type SnapshotScope,
  type SnapshotSection
} from '~/utils/storageSnapshot'

useHead({
  title: '开发者检视 · 本地缓存与同步 · Noa.Atlas'
})

type BrowserBucket = OfflineStoreName | 'localStorage' | 'sessionStorage' | 'cacheStorage'

type SelectedEntry =
  | { kind: 'idb'; entry: Readonly<IndexedDbEntrySummary> }
  | { kind: 'web'; entry: Readonly<WebStorageEntrySummary> }
  | { kind: 'cache'; bucket: { readonly name: string; readonly entryCount: number; readonly urls: readonly string[] } }

const STORE_LABELS: Record<OfflineStoreName, string> = {
  metadata: 'metadata',
  taskEntities: 'taskEntities',
  taskDetails: 'taskDetails',
  taskQueries: 'taskQueries',
  starMaps: 'starMaps',
  pageStates: 'pageStates',
  drafts: 'drafts',
  outbox: 'outbox'
}

const api = useAtlasApi()
const cache = useAtlasCache()
const inspector = useLocalStorageInspector()
const toast = useToast()

const activeBucket = ref<BrowserBucket>('outbox')
const searchQuery = ref('')
const selectedKey = ref<string | null>(null)

const deleteConfirmOpen = ref(false)
const pendingDelete = ref<SelectedEntry | null>(null)
const deleting = ref(false)

// 快照导出状态
const exportScope = ref<SnapshotScope>('current_workspace')
const exportSections = ref<Record<SnapshotSection, boolean>>({
  outbox: true,
  drafts: true,
  pageStates: true,
  readonlyCache: false
})
const exporting = ref(false)

// 快照导入状态
const fileInputRef = ref<HTMLInputElement | null>(null)
const selectedFileName = ref<string | null>(null)
const inspectResult = ref<SnapshotInspectResult | null>(null)
const importRemap = ref(false)
const importMode = ref<SnapshotImportMode>('merge_skip')
const importReadonlyCache = ref(false)
const importing = ref(false)
const lastImportResult = ref<SnapshotImportResult | null>(null)

// 危险区清空状态
const wipeModalOpen = ref(false)
const wiping = ref(false)

const currentNamespace = computed(() => {
  const ns = cache.resolveNamespace()
  return {
    userId: ns?.userId ?? api.authUser.value?.principalId ?? null,
    workspaceId: ns?.workspaceId ?? api.activeWorkspaceId.value ?? null
  }
})

const inventory = computed(() => inspector.inventory.value)

const bucketTabs = computed<Array<{ id: BrowserBucket; label: string; count: number }>>(() => {
  const inv = inventory.value
  const idbTabs = OFFLINE_STORES.map(store => ({
    id: store as BrowserBucket,
    label: STORE_LABELS[store],
    count: inv?.stores[store]?.totalCount ?? 0
  }))
  return [
    ...idbTabs,
    { id: 'localStorage', label: 'localStorage', count: inv?.localStorageEntries.length ?? 0 },
    { id: 'sessionStorage', label: 'sessionStorage', count: inv?.sessionStorageEntries.length ?? 0 },
    { id: 'cacheStorage', label: 'SW Cache', count: inv?.cacheBuckets.length ?? 0 }
  ]
})

const normalizedQuery = computed(() => searchQuery.value.trim().toLowerCase())

const filteredIdbEntries = computed(() => {
  if (!inventory.value) return []
  if (activeBucket.value === 'localStorage' || activeBucket.value === 'sessionStorage' || activeBucket.value === 'cacheStorage') return []
  const list = inventory.value.entriesByStore[activeBucket.value] ?? []
  const q = normalizedQuery.value
  return q ? list.filter(i => i.key.toLowerCase().includes(q) || i.localKey.toLowerCase().includes(q) || i.workspaceId.toLowerCase().includes(q)) : list
})

const filteredWebEntries = computed(() => {
  if (!inventory.value || (activeBucket.value !== 'localStorage' && activeBucket.value !== 'sessionStorage')) return []
  const list = activeBucket.value === 'localStorage' ? inventory.value.localStorageEntries : inventory.value.sessionStorageEntries
  const q = normalizedQuery.value
  return q ? list.filter(i => i.key.toLowerCase().includes(q) || i.category.toLowerCase().includes(q)) : list
})

const filteredCacheBuckets = computed(() => {
  if (!inventory.value || activeBucket.value !== 'cacheStorage') return []
  const q = normalizedQuery.value
  return q ? inventory.value.cacheBuckets.filter(b => b.name.toLowerCase().includes(q) || b.urls.some(u => u.toLowerCase().includes(q))) : inventory.value.cacheBuckets
})

const selectedEntry = computed<SelectedEntry | null>(() => {
  if (!selectedKey.value) return null
  if (activeBucket.value === 'localStorage' || activeBucket.value === 'sessionStorage') {
    const found = filteredWebEntries.value.find(e => e.key === selectedKey.value)
    return found ? { kind: 'web', entry: found } : null
  }
  if (activeBucket.value === 'cacheStorage') {
    const found = filteredCacheBuckets.value.find(b => b.name === selectedKey.value)
    return found ? { kind: 'cache', bucket: found } : null
  }
  const found = filteredIdbEntries.value.find(e => e.key === selectedKey.value)
  return found ? { kind: 'idb', entry: found } : null
})

const formattedPreviewText = computed<string>(() => {
  const sel = selectedEntry.value
  if (!sel) return ''
  if (sel.kind === 'idb') {
    try {
      return JSON.stringify(sel.entry.value, null, 2)
    } catch {
      return String(sel.entry.value)
    }
  }
  if (sel.kind === 'web') {
    if (sel.entry.masked) return ''
    const raw = sel.entry.rawValue ?? ''
    try {
      return JSON.stringify(JSON.parse(raw), null, 2)
    } catch {
      return raw
    }
  }
  return sel.bucket.urls.join('\n') || '(空缓存桶)'
})

const currentDraftCount = computed(() => {
  if (!inventory.value) return 0
  return (inventory.value.currentComposerDraft ? 1 : 0) + inventory.value.currentTaskDrafts.length
})

const totalOutboxAndDraftCount = computed(() => {
  if (!inventory.value) return 0
  const currentTotal = inventory.value.currentOutbox.length + currentDraftCount.value
  const otherTotal = inventory.value.otherWorkspaces.reduce(
    (sum, ws) => sum + ws.outboxCount + ws.draftCount,
    0
  )
  return currentTotal + otherTotal
})

function formatTime(ts: number): string {
  if (!ts) return '—'
  try {
    return new Date(ts).toLocaleString()
  } catch {
    return '—'
  }
}

function selectBucket(bucket: BrowserBucket) {
  activeBucket.value = bucket
  selectedKey.value = null
}

async function handleRefresh() {
  try {
    await inspector.refreshInventory()
  } catch (err) {
    toast.add({
      title: '刷新存储盘点失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  }
}

async function copyPreview() {
  const sel = selectedEntry.value
  if (!sel || (sel.kind === 'web' && sel.entry.masked)) return
  if (typeof navigator === 'undefined' || !navigator.clipboard) return
  try {
    await navigator.clipboard.writeText(formattedPreviewText.value)
    toast.add({ title: '已复制到剪贴板', color: 'success' })
  } catch {
    toast.add({ title: '复制失败', color: 'error' })
  }
}

function requestDelete(sel: SelectedEntry) {
  if (sel.kind === 'cache') return
  if (sel.kind === 'web' && sel.entry.masked) return
  const needsConfirm = (sel.kind === 'idb' && (sel.entry.store === 'outbox' || sel.entry.store === 'drafts'))
    || (sel.kind === 'web' && sel.entry.category === 'draft')
  if (needsConfirm) {
    pendingDelete.value = sel
    deleteConfirmOpen.value = true
    return
  }
  void executeDelete(sel)
}

async function executeDelete(sel: SelectedEntry) {
  if (sel.kind === 'cache') return
  deleting.value = true
  try {
    if (sel.kind === 'idb') {
      await inspector.deleteIndexedDbEntry(sel.entry.store, sel.entry.key)
    } else {
      await inspector.deleteWebStorageKey(sel.entry.area, sel.entry.key)
    }
    selectedKey.value = null
    deleteConfirmOpen.value = false
    pendingDelete.value = null
    toast.add({ title: '已删除该条本地记录', color: 'success' })
  } catch (err) {
    toast.add({
      title: '删除失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    deleting.value = false
  }
}

async function handleExportSnapshot() {
  const sections = (Object.keys(exportSections.value) as SnapshotSection[]).filter(
    key => exportSections.value[key]
  )
  if (sections.length === 0) {
    toast.add({ title: '请至少选择一个导出分类', color: 'warning' })
    return
  }
  exporting.value = true
  try {
    const snapshot = await buildStorageSnapshot({
      userId: currentNamespace.value.userId,
      workspaceId: currentNamespace.value.workspaceId,
      scope: exportScope.value,
      includedSections: sections
    })
    const json = JSON.stringify(snapshot, null, 2)
    const blob = new Blob([json], { type: 'application/json;charset=utf-8' })
    const url = URL.createObjectURL(blob)
    const stamp = new Date().toISOString().replace(/[:.]/g, '-')
    const link = document.createElement('a')
    link.href = url
    link.download = `noa-atlas-storage-snapshot-${stamp}.json`
    document.body.appendChild(link)
    link.click()
    document.body.removeChild(link)
    URL.revokeObjectURL(url)
    toast.add({ title: '脱敏快照已导出', color: 'success' })
  } catch (err) {
    toast.add({
      title: '导出失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    exporting.value = false
  }
}

function triggerFileSelect() {
  fileInputRef.value?.click()
}

async function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return

  selectedFileName.value = file.name
  lastImportResult.value = null
  try {
    const rawText = await file.text()
    const result = inspectStorageSnapshot(rawText, currentNamespace.value)
    inspectResult.value = result
    importRemap.value = result.ok ? result.namespaceMismatch : false
    importMode.value = 'merge_skip'
    importReadonlyCache.value = false
  } catch (err) {
    inspectResult.value = {
      ok: false,
      error: err instanceof Error ? err.message : '读取文件失败',
      strippedProtectedKeysCount: 0,
      namespaceMismatch: false,
      userMismatch: false,
      workspaceMismatch: false,
      counts: { outbox: 0, drafts: 0, pageStates: 0, readonlyCache: 0, webStorage: 0, total: 0 }
    }
  }
}

async function handleConfirmImport() {
  if (!inspectResult.value?.ok || !inspectResult.value.snapshot) return
  importing.value = true
  try {
    const result = await applyStorageSnapshotImport(inspectResult.value.snapshot, {
      currentNamespace: currentNamespace.value,
      mode: importMode.value,
      remapToCurrentNamespace: importRemap.value,
      includeReadonlyCache: importReadonlyCache.value
    })
    lastImportResult.value = result
    await inspector.refreshInventory()
    toast.add({
      title: '快照导入完成',
      description: `已写入 ${result.importedCount} 条，跳过 ${result.skippedCount} 条`,
      color: 'success'
    })
  } catch (err) {
    toast.add({
      title: '导入失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    importing.value = false
  }
}

async function handleWipeAll() {
  wiping.value = true
  try {
    await inspector.wipeAllLocalDataPreservingAuth()
    selectedKey.value = null
    wipeModalOpen.value = false
    toast.add({
      title: '已彻底清空本地数据',
      description: '登录凭据已保留。',
      color: 'success'
    })
  } catch (err) {
    toast.add({
      title: '清空失败',
      description: err instanceof Error ? err.message : '未知错误',
      color: 'error'
    })
  } finally {
    wiping.value = false
  }
}

onMounted(() => {
  void handleRefresh()
})
</script>

<template>
  <LocalStorageShell title="开发者检视">
    <template #actions>
      <UButton
        size="sm"
        color="neutral"
        variant="outline"
        icon="i-lucide-refresh-cw"
        label="刷新盘点"
        :loading="inspector.loading.value"
        @click="handleRefresh"
      />
    </template>

    <div class="min-w-0 space-y-6">
      <!-- 1. 原始存储浏览器 -->
      <section class="min-w-0 space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div class="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
          <div class="min-w-0">
            <h2 class="text-sm font-semibold text-default">原始存储浏览器</h2>
            <p class="mt-0.5 text-xs text-muted">
              只读检视 IndexedDB、Web Storage 与 Service Worker 缓存；受保护的认证凭据已强制屏蔽。
            </p>
          </div>
          <UInput
            v-model="searchQuery"
            size="sm"
            icon="i-lucide-search"
            placeholder="搜索 key、工作区 ID 或缓存 URL..."
            class="w-full sm:w-72"
          />
        </div>

        <div class="flex flex-wrap gap-1.5">
          <UButton v-for="tab in bucketTabs" :key="tab.id" size="xs" :color="activeBucket === tab.id ? 'primary' : 'neutral'" :variant="activeBucket === tab.id ? 'solid' : 'soft'" @click="selectBucket(tab.id)">
            <span>{{ tab.label }}</span>
            <UBadge size="xs" color="neutral" variant="subtle" :label="String(tab.count)" class="ml-1" />
          </UButton>
        </div>

        <div class="grid grid-cols-1 gap-4 lg:grid-cols-12">
          <!-- 条目列表 -->
          <div class="min-w-0 lg:col-span-5 rounded-lg bg-elevated/30 overflow-hidden">
            <div class="max-h-[420px] overflow-y-auto divide-y divide-default/50">
              <template v-if="activeBucket === 'localStorage' || activeBucket === 'sessionStorage'">
                <div v-if="filteredWebEntries.length === 0" class="px-4 py-8 text-center text-xs text-muted">当前分类下暂无匹配条目</div>
                <button
                  v-for="item in filteredWebEntries"
                  :key="item.key"
                  type="button"
                  class="w-full px-3.5 py-2.5 text-left transition-colors hover:bg-elevated/60"
                  :class="selectedKey === item.key ? 'bg-primary/10' : ''"
                  @click="selectedKey = item.key"
                >
                  <div class="flex min-w-0 items-center justify-between gap-2">
                    <span class="min-w-0 truncate font-mono text-xs font-medium text-default">{{ item.key }}</span>
                    <UBadge size="xs" :color="item.masked ? 'warning' : 'neutral'" variant="subtle" :label="item.masked ? '已屏蔽' : item.category" class="shrink-0" />
                  </div>
                  <div class="mt-1 flex items-center justify-between text-xs text-muted">
                    <span>{{ item.masked ? '[已屏蔽：认证凭据]' : formatBytes(item.estimatedBytes) }}</span>
                    <span>{{ item.area }}</span>
                  </div>
                </button>
              </template>

              <template v-else-if="activeBucket === 'cacheStorage'">
                <div v-if="filteredCacheBuckets.length === 0" class="px-4 py-8 text-center text-xs text-muted">暂无匹配的 SW 缓存桶</div>
                <button
                  v-for="bucket in filteredCacheBuckets"
                  :key="bucket.name"
                  type="button"
                  class="w-full px-3.5 py-2.5 text-left transition-colors hover:bg-elevated/60"
                  :class="selectedKey === bucket.name ? 'bg-primary/10' : ''"
                  @click="selectedKey = bucket.name"
                >
                  <div class="flex min-w-0 items-center justify-between gap-2">
                    <span class="min-w-0 truncate font-mono text-xs font-medium text-default">{{ bucket.name }}</span>
                    <UBadge size="xs" color="neutral" variant="subtle" :label="`${bucket.entryCount} 条`" class="shrink-0" />
                  </div>
                  <div class="mt-1 text-xs text-muted">
                    {{ bucket.isShell ? 'App Shell' : bucket.isShareTarget ? 'Share Target' : bucket.isMeta ? 'Meta' : 'Cache Bucket' }}
                  </div>
                </button>
              </template>

              <template v-else>
                <div v-if="filteredIdbEntries.length === 0" class="px-4 py-8 text-center text-xs text-muted">当前 store 下暂无匹配条目</div>
                <button
                  v-for="item in filteredIdbEntries"
                  :key="item.key"
                  type="button"
                  class="w-full px-3.5 py-2.5 text-left transition-colors hover:bg-elevated/60"
                  :class="selectedKey === item.key ? 'bg-primary/10' : ''"
                  @click="selectedKey = item.key"
                >
                  <div class="flex min-w-0 items-center justify-between gap-2">
                    <span class="min-w-0 truncate font-mono text-xs font-medium text-default">{{ item.localKey }}</span>
                    <UBadge
                      size="xs"
                      :color="item.workspaceId === currentNamespace.workspaceId ? 'primary' : 'neutral'"
                      variant="subtle"
                      :label="item.workspaceId === currentNamespace.workspaceId ? '当前工作区' : (item.workspaceId || '未命名')"
                      class="shrink-0"
                    />
                  </div>
                  <div class="mt-1 flex items-center justify-between text-xs text-muted">
                    <span>{{ formatBytes(item.estimatedBytes) }}</span>
                    <span>{{ formatTime(item.updatedAt) }}</span>
                  </div>
                </button>
              </template>
            </div>
          </div>

          <!-- 只读 JSON 预览面板 -->
          <div class="min-w-0 lg:col-span-7 rounded-lg bg-elevated/30 p-4 flex flex-col min-h-[320px]">
            <div v-if="!selectedEntry" class="flex-1 flex items-center justify-center text-xs text-muted">
              从左侧选择一条存储记录以查看只读格式化详情
            </div>

            <div v-else-if="selectedEntry.kind === 'web' && selectedEntry.entry.masked" class="flex-1 flex flex-col items-center justify-center gap-2 text-center px-4">
              <UIcon name="i-lucide-shield-alert" class="size-7 text-warning" />
              <div class="text-sm font-semibold text-default">[已屏蔽：认证凭据]</div>
              <p class="text-xs text-muted max-w-md break-words">
                键 <code class="font-mono break-all">{{ selectedEntry.entry.key }}</code> 命中受保护认证凭据规则，开发者检视器严禁预览、复制或在此删除该记录。
              </p>
            </div>

            <template v-else>
              <div class="flex flex-wrap items-center justify-between gap-2 pb-3 border-b border-default/50">
                <div class="min-w-0 flex-1">
                  <div class="break-all font-mono text-xs font-semibold text-default">
                    {{ selectedEntry.kind === 'cache' ? selectedEntry.bucket.name : selectedEntry.entry.key }}
                  </div>
                  <div class="text-xs text-muted mt-0.5">
                    <template v-if="selectedEntry.kind === 'idb'">{{ selectedEntry.entry.store }} · {{ formatBytes(selectedEntry.entry.estimatedBytes) }}</template>
                    <template v-else-if="selectedEntry.kind === 'web'">{{ selectedEntry.entry.area }} · {{ formatBytes(selectedEntry.entry.estimatedBytes) }}</template>
                    <template v-else>CacheStorage · {{ selectedEntry.bucket.entryCount }} 条 URL</template>
                  </div>
                </div>
                <div class="flex items-center gap-2 shrink-0">
                  <UButton size="xs" color="neutral" variant="soft" icon="i-lucide-copy" label="复制 JSON" @click="copyPreview" />
                  <UButton v-if="selectedEntry.kind !== 'cache'" size="xs" color="error" variant="soft" icon="i-lucide-trash-2" label="删除此条" @click="requestDelete(selectedEntry)" />
                </div>
              </div>

              <pre class="mt-3 flex-1 max-h-[340px] overflow-auto rounded-lg bg-default/70 p-3 font-mono text-xs text-default whitespace-pre-wrap break-all">{{ formattedPreviewText }}</pre>
            </template>
          </div>
        </div>
      </section>

      <!-- 2. 脱敏快照导出与预检导入 -->
      <section class="min-w-0 space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div>
          <h2 class="text-sm font-semibold text-default">脱敏快照导出与预检导入</h2>
          <p class="mt-0.5 text-xs text-muted">
            导出或恢复本地队列、草稿与界面状态（schemaVersion: 1）；所有认证凭据在导出与导入链路中均会强制剥离。
          </p>
        </div>

        <div class="grid grid-cols-1 gap-4 lg:grid-cols-2">
          <!-- 导出面板 -->
          <div class="min-w-0 rounded-lg bg-elevated/30 p-4 space-y-4">
            <div>
              <h3 class="text-sm font-semibold text-default">导出脱敏快照</h3>
              <p class="mt-0.5 text-xs text-muted">
                用于排障或跨设备迁移，自动排除刷新令牌与密钥。
              </p>
            </div>

            <div class="space-y-2">
              <div class="text-xs font-medium text-default">导出范围</div>
              <div class="flex flex-wrap gap-2">
                <UButton size="xs" :color="exportScope === 'current_workspace' ? 'primary' : 'neutral'" :variant="exportScope === 'current_workspace' ? 'solid' : 'soft'" label="当前工作区" @click="exportScope = 'current_workspace'" />
                <UButton size="xs" :color="exportScope === 'all_workspaces' ? 'primary' : 'neutral'" :variant="exportScope === 'all_workspaces' ? 'solid' : 'soft'" label="全部工作区" @click="exportScope = 'all_workspaces'" />
              </div>
            </div>

            <div class="space-y-2">
              <div class="text-xs font-medium text-default">包含内容</div>
              <div class="grid grid-cols-1 gap-2 text-xs sm:grid-cols-2">
                <UCheckbox v-model="exportSections.outbox" label="未同步队列 (outbox)" />
                <UCheckbox v-model="exportSections.drafts" label="本地草稿 (drafts)" />
                <UCheckbox v-model="exportSections.pageStates" label="界面状态 (pageStates)" />
                <UCheckbox v-model="exportSections.readonlyCache" label="只读缓存 (可选)" />
              </div>
            </div>

            <div class="rounded-lg bg-info/8 px-3 py-2 text-xs text-default">
              安全保证：导出前强制通过 <code class="font-mono">isProtectedAuthKey</code> 过滤，绝不写入刷新令牌或任何密钥。
            </div>

            <UButton
              size="sm"
              color="primary"
              icon="i-lucide-download"
              label="导出脱敏快照 (.json)"
              :loading="exporting"
              @click="handleExportSnapshot"
            />
          </div>

          <!-- 导入面板 -->
          <div class="min-w-0 rounded-lg bg-elevated/30 p-4 space-y-4">
            <div class="flex flex-wrap items-start justify-between gap-3">
              <div class="min-w-0">
                <h3 class="text-sm font-semibold text-default">预检与合并导入</h3>
                <p class="mt-0.5 text-xs text-muted">
                  先校验版本、来源工作区与安全剥离结果，确认后再合并写入。
                </p>
              </div>
              <input
                ref="fileInputRef"
                type="file"
                accept=".json,application/json"
                class="hidden"
                @change="handleFileChange"
              >
              <UButton
                size="xs"
                color="neutral"
                variant="soft"
                icon="i-lucide-upload"
                label="选择快照文件"
                @click="triggerFileSelect"
              />
            </div>

            <div v-if="selectedFileName" class="text-xs text-muted break-all">
              已选择文件：<span class="font-mono text-default">{{ selectedFileName }}</span>
            </div>

            <div v-if="inspectResult && !inspectResult.ok" class="rounded-lg bg-error/10 p-3 text-xs text-error break-words">
              {{ inspectResult.error }}
            </div>

            <div v-else-if="inspectResult?.ok && inspectResult.snapshot" class="space-y-3">
              <div class="rounded-lg bg-default/60 p-3 space-y-1.5 text-xs">
                <div class="flex flex-wrap items-center justify-between gap-1">
                  <span class="text-muted">格式版本 / 导出时间</span>
                  <span class="font-mono text-default break-all">v{{ inspectResult.snapshot.schemaVersion }} · {{ inspectResult.snapshot.exportedAt }}</span>
                </div>
                <div class="flex flex-wrap items-center justify-between gap-1">
                  <span class="text-muted">来源命名空间</span>
                  <span class="font-mono text-default break-all">
                    {{ inspectResult.snapshot.source.userId || '未知用户' }} / {{ inspectResult.snapshot.source.workspaceId || '未知工作区' }}
                  </span>
                </div>
                <div class="flex flex-wrap gap-x-3 gap-y-1 pt-1 text-muted">
                  <span>队列: <strong class="text-default">{{ inspectResult.counts.outbox }}</strong></span>
                  <span>草稿: <strong class="text-default">{{ inspectResult.counts.drafts }}</strong></span>
                  <span>界面状态: <strong class="text-default">{{ inspectResult.counts.pageStates }}</strong></span>
                  <span>只读缓存: <strong class="text-default">{{ inspectResult.counts.readonlyCache }}</strong></span>
                  <span>WebStorage: <strong class="text-default">{{ inspectResult.counts.webStorage }}</strong></span>
                </div>
              </div>

              <div
                v-if="inspectResult.namespaceMismatch"
                class="rounded-lg bg-warning/10 px-3 py-2 text-xs text-default"
              >
                来源账号或工作区与当前不一致，建议开启「重映射到当前工作区」。
              </div>

              <div
                v-if="inspectResult.strippedProtectedKeysCount > 0"
                class="rounded-lg bg-warning/10 px-3 py-2 text-xs text-default"
              >
                已自动剥离 {{ inspectResult.strippedProtectedKeysCount }} 条受保护认证键，绝不覆盖登录态。
              </div>

              <div class="space-y-2 text-xs">
                <UCheckbox v-model="importRemap" label="重映射到当前工作区" />
                <UCheckbox v-model="importReadonlyCache" label="同时导入只读缓存（默认关闭）" />
                <div class="flex flex-wrap items-center gap-2 pt-1">
                  <span class="text-muted">冲突策略：</span>
                  <UButton size="xs" :color="importMode === 'merge_skip' ? 'primary' : 'neutral'" :variant="importMode === 'merge_skip' ? 'solid' : 'soft'" label="跳过已有项（默认）" @click="importMode = 'merge_skip'" />
                  <UButton size="xs" :color="importMode === 'merge_overwrite' ? 'warning' : 'neutral'" :variant="importMode === 'merge_overwrite' ? 'solid' : 'soft'" label="覆盖已有项" @click="importMode = 'merge_overwrite'" />
                </div>
              </div>

              <UButton
                size="sm"
                color="primary"
                icon="i-lucide-check"
                label="确认导入"
                :loading="importing"
                @click="handleConfirmImport"
              />
            </div>

            <div
              v-if="lastImportResult"
              class="rounded-lg bg-success/10 p-3 text-xs space-y-1.5"
            >
              <div class="font-medium text-default">
                导入完成：写入 {{ lastImportResult.importedCount }} 条，跳过 {{ lastImportResult.skippedCount }} 条
                <span v-if="lastImportResult.remappedCount > 0">，重映射 {{ lastImportResult.remappedCount }} 条</span>。
              </div>
              <div>
                <NuxtLink :to="STORAGE_PATH" class="font-medium text-primary hover:underline">
                  前往同步与草稿页检查差异 →
                </NuxtLink>
              </div>
            </div>
          </div>
        </div>
      </section>

      <!-- 3. 底部危险区 -->
      <section class="min-w-0 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
        <div class="rounded-lg bg-error/8 p-4 flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
          <div class="min-w-0 space-y-1">
            <h2 class="text-sm font-semibold text-error">危险区 · 彻底清空本地数据</h2>
            <p class="text-xs text-muted">
              清空所有工作区的 IndexedDB 离线数据、本地草稿、界面状态与 SW 缓存。操作将保留您的登录凭据。
            </p>
          </div>
          <UButton
            size="sm"
            color="error"
            variant="solid"
            icon="i-lucide-trash-2"
            label="彻底清空本地数据"
            class="shrink-0"
            @click="wipeModalOpen = true"
          />
        </div>
      </section>
    </div>

    <!-- 单条删除确认弹窗 -->
    <UModal v-model:open="deleteConfirmOpen" title="确认删除本地记录" :ui="{ content: 'sm:max-w-md' }">
      <template #body>
        <div class="space-y-4 text-xs">
          <p class="text-default">
            该记录属于离线队列或本地草稿，删除后无法恢复。确认继续删除吗？
          </p>
          <div v-if="pendingDelete && pendingDelete.kind !== 'cache'" class="rounded-lg bg-elevated/50 p-2.5 font-mono text-default break-all">
            {{ pendingDelete.kind === 'idb' ? pendingDelete.entry.key : pendingDelete.entry.key }}
          </div>
          <div class="flex justify-end gap-2">
            <UButton size="sm" color="neutral" variant="ghost" label="取消" @click="deleteConfirmOpen = false" />
            <UButton
              size="sm"
              color="error"
              label="确认删除"
              :loading="deleting"
              @click="pendingDelete && executeDelete(pendingDelete)"
            />
          </div>
        </div>
      </template>
    </UModal>

    <!-- 危险区彻底清空二次确认弹窗 -->
    <UModal v-model:open="wipeModalOpen" title="确认彻底清空本地数据" :ui="{ content: 'sm:max-w-lg' }">
      <template #body>
        <div class="space-y-4 text-xs">
          <div class="rounded-lg border border-error/40 bg-error/8 p-3 text-default space-y-1">
            <div class="font-semibold text-error">此操作不可撤销</div>
            <p>将清空当前设备上全部工作区的离线队列、草稿、界面状态与离线缓存。</p>
          </div>

          <div v-if="totalOutboxAndDraftCount > 0" class="space-y-2">
            <div class="font-medium text-default">以下未同步队列与草稿将被永久清除：</div>
            <div class="rounded-lg border border-default/60 divide-y divide-default/50">
              <div
                v-if="(inventory?.currentOutbox.length ?? 0) > 0 || currentDraftCount > 0"
                class="flex items-center justify-between px-3 py-2"
              >
                <span class="font-medium text-default">当前工作区</span>
                <span class="text-muted">
                  队列 {{ inventory?.currentOutbox.length ?? 0 }} 条 · 草稿 {{ currentDraftCount }} 条
                </span>
              </div>
              <div
                v-for="wsItem in inventory?.otherWorkspaces.filter(w => w.outboxCount > 0 || w.draftCount > 0) ?? []"
                :key="wsItem.workspaceId"
                class="flex items-center justify-between px-3 py-2"
              >
                <span class="font-medium text-default">{{ wsItem.workspaceName }}</span>
                <span class="text-muted">
                  队列 {{ wsItem.outboxCount }} 条 · 草稿 {{ wsItem.draftCount }} 条
                </span>
              </div>
            </div>
          </div>
          <div v-else class="text-muted">
            当前及历史工作区均无未同步队列或草稿。
          </div>

          <div class="rounded-lg border border-success/35 bg-success/8 px-3 py-2 text-default">
            登录态保护：您的登录凭据（如刷新令牌与会话状态）将被完整保留，不会退出登录。
          </div>

          <div class="flex justify-end gap-2">
            <UButton size="sm" color="neutral" variant="ghost" label="取消" @click="wipeModalOpen = false" />
            <UButton
              size="sm"
              color="error"
              label="确认彻底清空"
              :loading="wiping"
              @click="handleWipeAll"
            />
          </div>
        </div>
      </template>
    </UModal>
  </LocalStorageShell>
</template>
