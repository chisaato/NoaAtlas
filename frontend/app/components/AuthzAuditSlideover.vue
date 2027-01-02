<script setup lang="ts">
import type { AuthzAuditEventItem } from '~/types/atlas'

const props = defineProps<{
  open: boolean
  workspaceId: string
  projectId?: string | null
  title?: string
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
}>()

const api = useAtlasApi()
const events = ref<AuthzAuditEventItem[]>([])
const loading = ref(false)
const loadError = ref<string | null>(null)
const actionFilter = ref('')

const ACTION_LABELS: Record<string, string> = {
  'workspace.member_upserted': '更新工作区成员',
  'workspace.member_removed': '移出工作区成员',
  'workspace.member_left': '成员主动退出工作区',
  'scheme.created': '新建权限方案',
  'scheme.cloned': '复制权限方案',
  'scheme.updated': '修改权限方案',
  'scheme.deleted': '删除权限方案',
  'scheme.default_changed': '变更默认权限方案',
  'group.created': '新建用户组',
  'group.updated': '修改用户组',
  'group.deleted': '删除用户组',
  'group.member_added': '添加组成员',
  'group.member_removed': '移出组成员',
  'project.acl_upserted': '更新项目授权 (ACL)',
  'project.acl_deleted': '移除项目授权 (ACL)',
  'project.scheme_changed': '变更项目权限方案',
  'project.overrides_replaced': '更新个人权限覆盖',
  'project.override_deleted': '清除单条权限覆盖'
}

const filteredEvents = computed(() => {
  const q = actionFilter.value.trim().toLowerCase()
  if (!q) return events.value
  return events.value.filter((ev) => {
    const label = ACTION_LABELS[ev.action] ?? ''
    const hay = `${ev.action} ${label} ${ev.actorDisplayName ?? ''} ${ev.summaryJson}`.toLowerCase()
    return hay.includes(q)
  })
})

function formatSummary(raw: string): string {
  if (!raw) return ''
  try {
    const obj = JSON.parse(raw) as Record<string, unknown>
    const pairs: string[] = []
    for (const [k, v] of Object.entries(obj)) {
      if (v === null || v === undefined || v === '') continue
      if (Array.isArray(v)) {
        pairs.push(`${k}: ${v.length} 项`)
      } else {
        pairs.push(`${k}: ${String(v)}`)
      }
      if (pairs.length >= 4) break
    }
    return pairs.join(' · ')
  } catch {
    return raw
  }
}

function formatTime(iso: string): string {
  try {
    return new Date(iso).toLocaleString('zh-CN', { hour12: false })
  } catch {
    return iso
  }
}

async function loadEvents() {
  if (!props.workspaceId) return
  loading.value = true
  loadError.value = null
  try {
    events.value = await api.listAuthzAuditEvents(props.workspaceId, {
      projectId: props.projectId ?? undefined,
      limit: 80
    })
  } catch (err) {
    events.value = []
    loadError.value = err instanceof Error ? err.message : '加载审计日志失败'
  } finally {
    loading.value = false
  }
}

watch(
  () => [props.open, props.workspaceId, props.projectId],
  ([isOpen]) => {
    if (isOpen) void loadEvents()
  }
)
</script>

<template>
  <USlideover
    :open="open"
    :title="title || (projectId ? '项目授权审计日志' : '工作区授权审计日志')"
    description="记录权限方案、用户组、成员角色与个人覆盖的变更轨迹（最多展示最近 80 条）。"
    :ui="{ content: 'sm:max-w-xl' }"
    @update:open="(val) => emit('update:open', val)"
  >
    <template #body>
      <div class="space-y-4">
        <div class="flex items-center gap-2">
          <UInput
            v-model="actionFilter"
            icon="i-lucide-search"
            placeholder="筛选动作、操作人或摘要关键字"
            size="sm"
            class="min-w-0 flex-1"
          />
          <UButton
            size="sm"
            color="neutral"
            variant="soft"
            icon="i-lucide-refresh-cw"
            label="刷新"
            :loading="loading"
            @click="loadEvents"
          />
        </div>

        <UAlert v-if="loadError" color="error" variant="subtle" icon="i-lucide-alert-circle" :title="loadError" />

        <div v-if="loading && events.length === 0" class="space-y-2">
          <USkeleton v-for="n in 5" :key="n" class="h-14 w-full rounded-lg" />
        </div>

        <div v-else-if="filteredEvents.length === 0" class="rounded-lg bg-elevated/30 px-4 py-8 text-center text-xs text-muted">
          暂无匹配的审计记录
        </div>

        <div v-else class="divide-y divide-default/60">
          <article v-for="ev in filteredEvents" :key="ev.id" class="space-y-1 py-3 text-xs">
            <div class="flex flex-wrap items-center justify-between gap-2">
              <div class="flex flex-wrap items-center gap-1.5 min-w-0">
                <UBadge color="neutral" variant="subtle" size="xs">
                  {{ ACTION_LABELS[ev.action] || ev.action }}
                </UBadge>
                <span class="font-medium text-default break-words">
                  {{ ev.actorDisplayName || '系统' }}
                </span>
              </div>
              <span class="text-muted tabular-nums shrink-0">{{ formatTime(ev.createdAt) }}</span>
            </div>
            <div class="font-mono text-xs text-muted/80 break-all">{{ ev.action }}</div>
            <p v-if="formatSummary(ev.summaryJson)" class="text-xs text-muted break-words">
              {{ formatSummary(ev.summaryJson) }}
            </p>
          </article>
        </div>
      </div>
    </template>
  </USlideover>
</template>
