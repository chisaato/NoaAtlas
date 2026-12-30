<script setup lang="ts">
import { formatOutboxKindLabel, type OutboxItem } from '~/utils/offlineOutbox'
import { STORAGE_PATH } from '~/utils/settingsNav'

const sync = useOfflineSync()
const pwa = usePwa()

const isOpen = computed({
  get: () => sync.drawerOpen.value,
  set: (v: boolean) => { sync.drawerOpen.value = v }
})

function statusBadge(status: OutboxItem['status']): { label: string; color: 'warning' | 'error' | 'info' | 'neutral' } {
  switch (status) {
    case 'pending': return { label: '待同步', color: 'warning' }
    case 'syncing': return { label: '同步中', color: 'info' }
    case 'failed': return { label: '同步失败', color: 'error' }
    case 'conflict': return { label: '内容冲突', color: 'error' }
  }
}
</script>

<template>
  <USlideover
    v-model:open="isOpen"
    title="离线同步队列"
    description="查看待同步写入、重试失败项或处理正文冲突"
    :ui="{ content: 'max-w-lg w-full' }"
  >
    <template #body>
      <div class="space-y-4">
        <div class="flex items-center justify-between gap-2 rounded-lg border border-default bg-elevated/40 px-3 py-2 text-xs">
          <div class="flex items-center gap-2 min-w-0">
            <UIcon
              :name="pwa.isOnline.value ? 'i-lucide-cloud' : 'i-lucide-wifi-off'"
              class="size-4 shrink-0"
              :class="pwa.isOnline.value ? 'text-primary' : 'text-warning'"
            />
            <span class="truncate text-default">
              {{ pwa.isOnline.value ? '网络已连接' : '离线中，恢复网络后自动按序同步' }}
            </span>
          </div>
          <div class="flex shrink-0 items-center gap-1.5">
            <UButton
              size="xs"
              color="neutral"
              variant="ghost"
              icon="i-lucide-database"
              label="完整中心"
              :to="STORAGE_PATH"
              @click="isOpen = false"
            />
            <UButton
              size="xs"
              color="primary"
              variant="soft"
              label="全部重试"
              :loading="sync.syncing.value"
              :disabled="!pwa.isOnline.value || (sync.pendingCount.value === 0 && sync.failedCount.value === 0)"
              @click="sync.flushQueue({ includeFailed: true })"
            />
          </div>
        </div>

        <div v-if="sync.items.value.length === 0" class="flex flex-col items-center justify-center py-12 text-center space-y-2">
          <UIcon name="i-lucide-check-circle-2" class="size-8 text-success" />
          <div class="text-sm font-medium text-default">所有本地修改均已同步</div>
          <p class="text-xs text-muted">断网期间的任务编辑、新建和评论会暂存在这里。</p>
        </div>

        <div v-else class="space-y-3">
          <div
            v-for="item in sync.items.value"
            :key="item.id"
            class="rounded-lg border border-default bg-default p-3.5 space-y-2.5"
          >
            <div class="flex items-start justify-between gap-2">
              <div class="min-w-0 space-y-0.5">
                <div class="flex items-center gap-2">
                  <UBadge :color="statusBadge(item.status).color" variant="subtle" size="sm">
                    {{ statusBadge(item.status).label }}
                  </UBadge>
                  <span class="text-xs text-muted">{{ formatOutboxKindLabel(item.kind) }}</span>
                </div>
                <div class="text-sm font-medium text-default truncate">
                  {{ item.label }}
                </div>
              </div>
              <span class="font-mono text-xs text-muted shrink-0 tabular-nums">
                {{ new Date(item.createdAt).toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit' }) }}
              </span>
            </div>

            <p v-if="item.error" class="text-xs text-error">
              {{ item.error }}
            </p>

            <!-- 409 正文/标题冲突并排对比与三选一裁决 -->
            <div v-if="item.status === 'conflict' && item.conflict" class="space-y-2.5">
              <div class="grid gap-2 sm:grid-cols-2">
                <div class="rounded-lg border border-warning/40 bg-warning/5 p-2.5 space-y-1">
                  <div class="text-xs font-medium text-warning">本地修改</div>
                  <div v-if="item.conflict.localTitle !== undefined" class="text-xs font-semibold text-default break-words">
                    {{ item.conflict.localTitle }}
                  </div>
                  <pre
                    v-if="item.conflict.localDescriptionMd !== undefined"
                    class="max-h-32 overflow-y-auto whitespace-pre-wrap break-words font-sans text-xs text-default"
                  >{{ item.conflict.localDescriptionMd || '（空正文）' }}</pre>
                </div>

                <div class="rounded-lg border border-info/40 bg-info/5 p-2.5 space-y-1">
                  <div class="text-xs font-medium text-info">云端最新版本</div>
                  <div class="text-xs font-semibold text-default break-words">
                    {{ item.conflict.serverTitle }}
                  </div>
                  <pre
                    class="max-h-32 overflow-y-auto whitespace-pre-wrap break-words font-sans text-xs text-default"
                  >{{ item.conflict.serverDescriptionMd || '（空正文）' }}</pre>
                </div>
              </div>

              <div class="flex flex-wrap items-center gap-2">
                <UButton
                  size="xs"
                  color="warning"
                  variant="solid"
                  label="覆盖云端"
                  :disabled="!pwa.isOnline.value"
                  @click="sync.resolveConflictOverwrite(item.id)"
                />
                <UButton
                  size="xs"
                  color="neutral"
                  variant="soft"
                  label="采用云端"
                  @click="sync.resolveConflictUseServer(item.id)"
                />
                <UButton
                  size="xs"
                  color="neutral"
                  variant="ghost"
                  icon="i-lucide-copy"
                  label="复制本地"
                  @click="sync.copyConflictLocal(item)"
                />
              </div>
            </div>

            <!-- 普通待同步/失败操作 -->
            <div v-else class="flex items-center justify-end gap-2">
              <UButton
                v-if="item.status === 'failed' || item.status === 'pending'"
                size="xs"
                color="primary"
                variant="soft"
                label="重试"
                :disabled="!pwa.isOnline.value"
                @click="sync.retryItem(item.id)"
              />
              <UButton
                size="xs"
                color="neutral"
                variant="ghost"
                label="放弃"
                @click="sync.discardItem(item.id)"
              />
            </div>
          </div>
        </div>
      </div>
    </template>
  </USlideover>
</template>
