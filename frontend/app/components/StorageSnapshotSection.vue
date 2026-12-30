<script setup lang="ts">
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

const props = defineProps<{
  currentNamespace: {
    userId: string | null
    workspaceId: string | null
  }
}>()

const emit = defineEmits<{
  imported: []
}>()

const toast = useToast()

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
      userId: props.currentNamespace.userId,
      workspaceId: props.currentNamespace.workspaceId,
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
    const result = inspectStorageSnapshot(rawText, props.currentNamespace)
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
      currentNamespace: props.currentNamespace,
      mode: importMode.value,
      remapToCurrentNamespace: importRemap.value,
      includeReadonlyCache: importReadonlyCache.value
    })
    lastImportResult.value = result
    emit('imported')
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
</script>

<template>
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
</template>
