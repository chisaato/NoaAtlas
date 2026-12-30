<script setup lang="ts">
import { formatBytes } from '~/utils/localStorageInspector'
import { formatOutboxKindLabel, type OutboxItem } from '~/utils/offlineOutbox'
import type { TaskDetailDirtyField } from '~/utils/pagePersistence'
import { STORAGE_CACHE_PATH } from '~/utils/settingsNav'

const pwa = usePwa()
const ws = useAtlasWorkspace()
const sync = useOfflineSync()
const inspector = useLocalStorageInspector()
const diff = useLocalStorageSyncDiff()
const toast = useToast()

const switchingWorkspaceId = ref<string | null>(null)
const requestingPersist = ref(false)
const clearingShareTarget = ref(false)

async function loadInitialState() {
  await sync.hydrateOutbox(true)
  await inspector.refreshInventory()
}

onMounted(() => {
  void loadInitialState()
})

watch(() => ws.activeWorkspaceId.value, () => {
  diff.resetDiffState()
  void loadInitialState()
})

const inv = computed(() => inspector.inventory.value)

const otherWorkspacesWithPending = computed(() =>
  (inv.value?.otherWorkspaces ?? []).filter(w => w.outboxCount > 0 || w.draftCount > 0)
)

const hasAnyLocalPending = computed(() => {
  if (!inv.value) return false
  return inv.value.currentOutbox.length > 0
    || inv.value.currentTaskDrafts.length > 0
    || Boolean(inv.value.currentComposerDraft)
})

const quotaText = computed(() => {
  const q = inv.value?.quota
  if (!q || q.usage === null) return '正在估算…'
  if (q.quota === null || q.quota <= 0) return formatBytes(q.usage)
  const pct = Math.min(100, Math.round((q.usage / q.quota) * 100))
  return `${formatBytes(q.usage)} / ${formatBytes(q.quota)}（${pct}%）`
})

const persistenceText = computed(() => {
  const p = inv.value?.quota.persisted
  if (p === true) return '已开启持久保护'
  if (p === false) return '常规存储（可开启保护）'
  return '浏览器未报告'
})

function outboxStatusBadge(status: OutboxItem['status']): { label: string; color: 'warning' | 'error' | 'info' | 'neutral' } {
  switch (status) {
    case 'pending': return { label: '待同步', color: 'warning' }
    case 'syncing': return { label: '同步中', color: 'info' }
    case 'failed': return { label: '失败', color: 'error' }
    case 'conflict': return { label: '冲突', color: 'error' }
  }
}

function dirtyFieldLabel(field: TaskDetailDirtyField): string {
  switch (field) {
    case 'title': return '标题'
    case 'description': return '正文'
    case 'comment': return '评论'
    case 'childTitle': return '子任务'
  }
}

async function handleRequestPersistence() {
  requestingPersist.value = true
  try {
    const granted = await inspector.requestStoragePersistence()
    if (granted === true) {
      toast.add({ title: '已开启持久化存储保护', color: 'success' })
    } else if (granted === false) {
      toast.add({ title: '浏览器暂未授予持久化保护', color: 'warning' })
    } else {
      toast.add({ title: '当前环境不支持持久存储请求', color: 'neutral' })
    }
  } finally {
    requestingPersist.value = false
  }
}

async function handleSwitchWorkspace(workspaceId: string) {
  switchingWorkspaceId.value = workspaceId
  try {
    await ws.switchWorkspace(workspaceId)
    diff.resetDiffState()
    await loadInitialState()
  } catch (err) {
    toast.add({
      title: '切换工作区失败',
      description: err instanceof Error ? err.message : '请稍后重试',
      color: 'error'
    })
  } finally {
    switchingWorkspaceId.value = null
  }
}

async function handleDiscardDetailDraft(taskId: string) {
  await inspector.discardTaskDetailDraftLocal(taskId)
  if (diff.phase.value === 'checked') {
    diff.resetDiffState()
  }
  toast.add({ title: '已丢弃任务详情草稿', color: 'neutral' })
}

async function handleDiscardComposerDraft() {
  await inspector.discardComposerDraftLocal()
  if (diff.phase.value === 'checked') {
    diff.resetDiffState()
  }
  toast.add({ title: '已丢弃新建任务草稿', color: 'neutral' })
}

async function handleClearShareTarget() {
  clearingShareTarget.value = true
  try {
    await inspector.clearShareTargetCache()
    toast.add({ title: '已清理 Share Target 暂存文件', color: 'success' })
  } finally {
    clearingShareTarget.value = false
  }
}
</script>

<template>
  <LocalStorageShell
    title="同步与草稿"
    subtitle="检查本地未同步修改与云端最新状态的差异，按需选择覆盖、保留或跳过"
  >
    <template #actions>
      <UButton
        size="sm"
        color="neutral"
        variant="soft"
        icon="i-lucide-hard-drive"
        label="缓存与清理"
        :to="STORAGE_CACHE_PATH"
      />
    </template>

    <div class="space-y-6">
      <!-- 顶部紧凑状态条 -->
      <section class="rounded-lg border border-default bg-default p-4 space-y-3">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <div class="flex flex-wrap items-center gap-x-5 gap-y-2 text-xs">
            <div class="flex items-center gap-2">
              <span
                class="inline-block size-2 rounded-full shrink-0"
                :class="pwa.isOnline.value ? 'bg-success' : 'bg-warning'"
              />
              <span class="font-medium text-default">
                {{ pwa.isOnline.value ? '网络在线' : '离线模式' }}
              </span>
            </div>

            <div class="text-muted">
              工作区：
              <span class="font-medium text-default">
                {{ ws.activeWorkspace.value?.name ?? '未选择' }}
              </span>
            </div>

            <div class="text-muted">
              占用：
              <span class="font-mono text-default">{{ quotaText }}</span>
            </div>

            <div class="flex items-center gap-1.5 text-muted">
              <span>保护：</span>
              <span class="text-default">{{ persistenceText }}</span>
              <UButton
                v-if="inv?.quota.persisted === false"
                size="xs"
                color="neutral"
                variant="link"
                label="尝试开启"
                :loading="requestingPersist"
                @click="handleRequestPersistence"
              />
            </div>
          </div>

          <div class="flex flex-wrap items-center gap-2">
            <UButton
              size="sm"
              color="neutral"
              variant="soft"
              icon="i-lucide-cloud-download"
              label="刷新云端缓存"
              :loading="diff.refreshingCache.value"
              :disabled="!pwa.isOnline.value || diff.checking.value || diff.applying.value"
              @click="diff.refreshCloudCacheOnly()"
            />
            <UButton
              size="sm"
              color="primary"
              icon="i-lucide-git-compare"
              label="检查差异"
              :loading="diff.checking.value"
              :disabled="!pwa.isOnline.value || diff.applying.value"
              @click="diff.runDiffCheck()"
            />
          </div>
        </div>

        <p v-if="!pwa.isOnline.value" class="text-xs text-warning">
          当前处于离线状态，「检查差异」与「刷新云端缓存」已禁用；你仍可查看或清理本地草稿与队列。
        </p>
      </section>

      <!-- 跨工作区未同步提醒横幅 -->
      <UAlert
        v-if="otherWorkspacesWithPending.length > 0"
        color="warning"
        variant="subtle"
        icon="i-lucide-alert-triangle"
        title="其他工作区存在未同步修改或本地草稿"
      >
        <template #description>
          <div class="mt-1.5 space-y-2 text-xs">
            <p class="text-default">
              以下工作区仍有待处理数据，建议切换过去核对，避免遗漏：
            </p>
            <div class="flex flex-wrap gap-2">
              <div
                v-for="other in otherWorkspacesWithPending"
                :key="other.workspaceId"
                class="flex items-center gap-2 rounded-lg border border-warning/40 bg-default/80 px-2.5 py-1.5"
              >
                <span class="font-medium text-default">{{ other.workspaceName }}</span>
                <span class="text-muted">
                  <template v-if="other.outboxCount > 0">队列 {{ other.outboxCount }}</template>
                  <template v-if="other.outboxCount > 0 && other.draftCount > 0"> · </template>
                  <template v-if="other.draftCount > 0">草稿 {{ other.draftCount }}</template>
                </span>
                <UButton
                  size="xs"
                  color="warning"
                  variant="soft"
                  label="切换"
                  :loading="switchingWorkspaceId === other.workspaceId"
                  @click="handleSwitchWorkspace(other.workspaceId)"
                />
              </div>
            </div>
          </div>
        </template>
      </UAlert>

      <!-- 两步差异审查与执行区 -->
      <section class="rounded-lg border border-default bg-default p-4 space-y-4">
        <div class="flex flex-wrap items-center justify-between gap-2">
          <div>
            <h2 class="text-sm font-semibold text-default">差异对比与选择性同步</h2>
            <p class="text-xs text-muted mt-0.5">
              第一步只读拉取云端最新任务进行对比；第二步逐项拍板后按依赖序应用。
            </p>
          </div>

          <div
            v-if="diff.phase.value === 'checked' && diff.diffItems.value.length > 0"
            class="flex flex-wrap items-center gap-2"
          >
            <UButton
              size="xs"
              color="primary"
              variant="soft"
              label="安全项全部推送"
              :disabled="diff.applying.value"
              @click="diff.applyBulkSafePush()"
            />
            <UButton
              size="xs"
              color="neutral"
              variant="soft"
              label="全部暂留 / 跳过"
              :disabled="diff.applying.value"
              @click="diff.applyBulkKeepOrSkip()"
            />
          </div>
        </div>

        <UAlert
          v-if="diff.checkError.value"
          color="error"
          variant="subtle"
          icon="i-lucide-circle-x"
          :title="diff.checkError.value"
        />

        <!-- 短路径：无改动 -->
        <div
          v-if="diff.phase.value === 'no_pending_changes'"
          class="flex flex-col sm:flex-row sm:items-center justify-between gap-3 rounded-lg border border-default bg-elevated/30 p-4"
        >
          <div class="flex items-center gap-2.5">
            <UIcon name="i-lucide-check-circle-2" class="size-5 text-success shrink-0" />
            <div>
              <div class="text-sm font-medium text-default">当前工作区无未同步改动</div>
              <p class="text-xs text-muted">Outbox 队列与本地草稿均为空，无需对比远端。</p>
            </div>
          </div>
          <UButton
            size="sm"
            color="primary"
            variant="soft"
            icon="i-lucide-cloud-download"
            label="刷新云端缓存"
            :loading="diff.refreshingCache.value"
            :disabled="!pwa.isOnline.value"
            @click="diff.refreshCloudCacheOnly()"
          />
        </div>

        <!-- 已应用汇总 -->
        <div
          v-else-if="diff.phase.value === 'applied' && diff.lastSummary.value"
          class="rounded-lg border border-default bg-elevated/30 p-4 space-y-2.5"
        >
          <div class="flex items-center justify-between gap-2">
            <div class="flex items-center gap-2">
              <UIcon
                :name="diff.lastSummary.value.failed > 0 ? 'i-lucide-alert-circle' : 'i-lucide-check-circle-2'"
                class="size-5 shrink-0"
                :class="diff.lastSummary.value.failed > 0 ? 'text-warning' : 'text-success'"
              />
              <span class="text-sm font-medium text-default">
                {{ diff.lastSummary.value.failed > 0 ? '部分条目同步失败' : '所选同步已全部执行完毕' }}
              </span>
            </div>
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              label="重新检查"
              :disabled="!pwa.isOnline.value"
              @click="diff.runDiffCheck()"
            />
          </div>

          <div class="flex flex-wrap gap-3 text-xs text-muted">
            <span>已推送 <strong class="text-default">{{ diff.lastSummary.value.pushed }}</strong></span>
            <span>采用云端 <strong class="text-default">{{ diff.lastSummary.value.usedServer }}</strong></span>
            <span>已丢弃 <strong class="text-default">{{ diff.lastSummary.value.discarded }}</strong></span>
            <span>暂留草稿 <strong class="text-default">{{ diff.lastSummary.value.kept }}</strong></span>
            <span>已跳过 <strong class="text-default">{{ diff.lastSummary.value.skipped }}</strong></span>
            <span v-if="diff.lastSummary.value.failed > 0" class="text-error">
              失败 <strong>{{ diff.lastSummary.value.failed }}</strong>
            </span>
          </div>

          <ul v-if="diff.lastSummary.value.errors.length > 0" class="space-y-1 text-xs text-error">
            <li v-for="err in diff.lastSummary.value.errors" :key="err.id">
              {{ err.title }}：{{ err.message }}
            </li>
          </ul>
        </div>

        <!-- 差异卡片列表 -->
        <div v-else-if="diff.phase.value === 'checked'" class="space-y-3">
          <SyncDiffEntryCard
            v-for="item in diff.diffItems.value"
            :key="item.id"
            :item="item"
            :decision="diff.decisions.value[item.id] ?? item.defaultDecision"
            :disabled="diff.applying.value"
            @update:decision="diff.setDecision(item.id, $event)"
          />

          <!-- 底部执行条 -->
          <div class="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-default bg-elevated/40 px-4 py-3">
            <div class="text-xs text-muted space-y-0.5">
              <div v-if="diff.hasBlockingUnresolved.value" class="text-warning font-medium">
                还有 {{ diff.unresolvedConflictCount.value }} 项冲突未拍板，请先选择处理策略后再应用。
              </div>
              <div v-else>
                将推送 {{ diff.decisionCounts.value.push }} 项 · 采用云端 {{ diff.decisionCounts.value.use_server }} 项 · 丢弃 {{ diff.decisionCounts.value.discard }} 项 · 暂留 {{ diff.decisionCounts.value.keep }} 项 · 跳过 {{ diff.decisionCounts.value.skip }} 项
              </div>
            </div>

            <UButton
              size="sm"
              color="primary"
              icon="i-lucide-play"
              label="应用所选并同步"
              :loading="diff.applying.value"
              :disabled="!pwa.isOnline.value || diff.hasBlockingUnresolved.value || diff.diffItems.value.length === 0"
              @click="diff.applySelectedSync()"
            />
          </div>
        </div>

        <!-- 初始待检查状态 -->
        <div
          v-else
          class="rounded-lg border border-dashed border-default px-4 py-6 text-center space-y-1.5"
        >
          <div class="text-sm font-medium text-default">
            {{ hasAnyLocalPending ? '检测到当前工作区有待同步项或草稿' : '当前工作区暂无待同步队列与草稿' }}
          </div>
          <p class="text-xs text-muted">
            点击右上角「检查差异」即可只读比对本地修改与云端最新状态，不会自动覆盖或擅自提交草稿。
          </p>
        </div>
      </section>

      <!-- 未同步队列与本地草稿清单 -->
      <div class="grid gap-4 lg:grid-cols-2">
        <!-- Outbox 队列 -->
        <section class="rounded-lg border border-default bg-default p-4 space-y-3">
          <div class="flex items-center justify-between gap-2">
            <h3 class="text-sm font-semibold text-default">
              离线队列（Outbox）
            </h3>
            <UBadge :color="(inv?.currentOutbox.length ?? 0) > 0 ? 'warning' : 'neutral'" variant="subtle" size="sm">
              {{ inv?.currentOutbox.length ?? 0 }} 项
            </UBadge>
          </div>

          <div v-if="!inv || inv.currentOutbox.length === 0" class="py-4 text-xs text-muted">
            当前工作区没有待同步写入。
          </div>

          <ul v-else class="space-y-2">
            <li
              v-for="ob in inv.currentOutbox"
              :key="ob.id"
              class="flex items-start justify-between gap-2 rounded-lg border border-default/80 bg-elevated/25 px-3 py-2"
            >
              <div class="min-w-0 space-y-0.5">
                <div class="flex items-center gap-1.5">
                  <UBadge :color="outboxStatusBadge(ob.status).color" variant="subtle" size="sm">
                    {{ outboxStatusBadge(ob.status).label }}
                  </UBadge>
                  <span class="text-xs text-muted">{{ formatOutboxKindLabel(ob.kind) }}</span>
                </div>
                <div class="text-xs font-medium text-default break-words">
                  {{ ob.label }}
                </div>
              </div>
              <span class="font-mono text-xs text-muted shrink-0 tabular-nums">
                {{ new Date(ob.createdAt).toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit' }) }}
              </span>
            </li>
          </ul>
        </section>

        <!-- 本地草稿与 Share Target 暂存 -->
        <section class="rounded-lg border border-default bg-default p-4 space-y-4">
          <!-- 任务详情草稿 -->
          <div class="space-y-2.5">
            <div class="flex items-center justify-between gap-2">
              <h3 class="text-sm font-semibold text-default">任务详情草稿</h3>
              <UBadge :color="(inv?.currentTaskDrafts.length ?? 0) > 0 ? 'info' : 'neutral'" variant="subtle" size="sm">
                {{ inv?.currentTaskDrafts.length ?? 0 }} 项
              </UBadge>
            </div>

            <div v-if="!inv || inv.currentTaskDrafts.length === 0" class="text-xs text-muted">
              当前工作区没有未提交的任务详情草稿。
            </div>

            <ul v-else class="space-y-2">
              <li
                v-for="draft in inv.currentTaskDrafts"
                :key="draft.taskId"
                class="flex items-center justify-between gap-2 rounded-lg border border-default/80 bg-elevated/25 px-3 py-2"
              >
                <div class="min-w-0 space-y-1">
                  <div class="text-xs font-medium text-default truncate">
                    {{ draft.title || `任务 ${draft.taskId}` }}
                  </div>
                  <div class="flex flex-wrap items-center gap-1.5">
                    <span class="font-mono text-xs text-muted">{{ draft.taskId }}</span>
                    <UBadge
                      v-for="f in draft.dirtyFields"
                      :key="f"
                      color="neutral"
                      variant="soft"
                      size="sm"
                    >
                      {{ dirtyFieldLabel(f) }}
                    </UBadge>
                  </div>
                </div>

                <div class="flex items-center gap-1 shrink-0">
                  <UButton
                    size="xs"
                    color="neutral"
                    variant="ghost"
                    label="编辑"
                    :to="`/tasks/${encodeURIComponent(draft.taskId)}`"
                  />
                  <UButton
                    size="xs"
                    color="error"
                    variant="ghost"
                    label="丢弃"
                    @click="handleDiscardDetailDraft(draft.taskId)"
                  />
                </div>
              </li>
            </ul>
          </div>

          <!-- 新建任务草稿 -->
          <div class="pt-3 border-t border-default/70 space-y-2">
            <div class="flex items-center justify-between gap-2">
              <h3 class="text-sm font-semibold text-default">新建任务草稿</h3>
              <UBadge :color="inv?.currentComposerDraft ? 'info' : 'neutral'" variant="subtle" size="sm">
                {{ inv?.currentComposerDraft ? '1 项' : '0 项' }}
              </UBadge>
            </div>

            <div
              v-if="inv?.currentComposerDraft"
              class="flex items-center justify-between gap-2 rounded-lg border border-default/80 bg-elevated/25 px-3 py-2"
            >
              <div class="min-w-0 space-y-0.5">
                <div class="text-xs font-medium text-default truncate">
                  {{ inv.currentComposerDraft.title || '未命名新建任务' }}
                </div>
                <p v-if="inv.currentComposerDraft.descriptionPreview" class="text-xs text-muted truncate">
                  {{ inv.currentComposerDraft.descriptionPreview }}
                </p>
              </div>
              <div class="flex items-center gap-1 shrink-0">
                <UButton
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  label="继续编辑"
                  to="/tasks/new"
                />
                <UButton
                  size="xs"
                  color="error"
                  variant="ghost"
                  label="丢弃"
                  @click="handleDiscardComposerDraft()"
                />
              </div>
            </div>
            <div v-else class="text-xs text-muted">
              暂无未提交的新建任务草稿。
            </div>
          </div>

          <!-- Share Target 暂存 -->
          <div class="pt-3 border-t border-default/70 flex items-center justify-between gap-3">
            <div class="space-y-0.5">
              <div class="text-sm font-semibold text-default">Share Target 暂存文件</div>
              <p class="text-xs text-muted">
                当前暂存 {{ inv?.shareTargetCount ?? 0 }} 个待附加文件
              </p>
            </div>
            <UButton
              size="xs"
              color="neutral"
              variant="soft"
              label="清理暂存"
              :loading="clearingShareTarget"
              :disabled="!inv || inv.shareTargetCount === 0"
              @click="handleClearShareTarget()"
            />
          </div>
        </section>
      </div>
    </div>
  </LocalStorageShell>
</template>
