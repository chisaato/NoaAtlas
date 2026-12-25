<script setup lang="ts">
import type {
  AdminProviderPolicy,
  AdminSettingsResponse,
  AdminUserItem,
  InviteCodeItem
} from '~/types/atlas'

useHead({
  title: '超管后台 · Noa.Atlas'
})

const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const loading = ref(true)
const forbidden = ref(false)
const settings = ref<AdminSettingsResponse | null>(null)
const users = ref<AdminUserItem[]>([])
const invites = ref<InviteCodeItem[]>([])
const savingSettings = ref(false)

const providerDraft = reactive<Record<string, { allowCreateUserOverride: string; allowedGroupsText: string; requireInvite: boolean }>>({})

const newUserForm = reactive({
  username: '',
  displayName: '',
  email: '',
  password: '',
  isInstanceAdmin: false
})
const creatingUser = ref(false)

const newInviteForm = reactive({
  note: '',
  maxUses: 1,
  expiresInDays: 7
})
const revealedInvite = ref<string | null>(null)
const creatingInvite = ref(false)

function syncDrafts(s: AdminSettingsResponse) {
  for (const p of s.configuredProviders) {
    const existing = s.providerPolicies[p.key]
    providerDraft[p.key] = {
      allowCreateUserOverride:
        existing?.allowCreateUserOverride === true
          ? 'allow'
          : existing?.allowCreateUserOverride === false
            ? 'deny'
            : 'inherit',
      allowedGroupsText: (existing?.allowedGroups ?? []).join(', '),
      requireInvite: Boolean(existing?.requireInvite)
    }
  }
}

async function loadAll() {
  loading.value = true
  forbidden.value = false
  try {
    await ws.refreshMetadata()
    if (!ws.meta.value.me?.isInstanceAdmin) {
      forbidden.value = true
      return
    }
    const [s, u, inv] = await Promise.all([
      api.getAdminSettings(),
      api.listAdminUsers(),
      api.listInvites()
    ])
    settings.value = s
    users.value = u
    invites.value = inv
    syncDrafts(s)
  } catch (err) {
    if (err instanceof Error && 'status' in err) {
      const status = (err as { status: number }).status
      if (status === 401) {
        await router.replace('/login?redirect=/admin')
        return
      }
      if (status === 403) {
        forbidden.value = true
        return
      }
    }
    toast.add({ title: '加载超管后台失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

onMounted(() => {
  void loadAll()
})

async function handleSaveSettings() {
  if (!settings.value) return
  savingSettings.value = true
  try {
    const policies: Record<string, AdminProviderPolicy> = {}
    for (const [key, draft] of Object.entries(providerDraft)) {
      policies[key] = {
        allowCreateUserOverride:
          draft.allowCreateUserOverride === 'allow'
            ? true
            : draft.allowCreateUserOverride === 'deny'
              ? false
              : null,
        allowedGroups: draft.allowedGroupsText
          .split(',')
          .map(s => s.trim())
          .filter(Boolean),
        requireInvite: draft.requireInvite
      }
    }

    const updated = await api.updateAdminSettings({
      allowLocalRegistration: settings.value.allowLocalRegistration,
      allowOidcCreateUser: settings.value.allowOidcCreateUser,
      defaultRole: settings.value.defaultRole,
      providerPolicies: policies
    })
    settings.value = updated
    syncDrafts(updated)
    toast.add({ title: '实例策略已保存并即时生效', color: 'success' })
  } catch (err) {
    toast.add({ title: '保存失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    savingSettings.value = false
  }
}

async function handleCreateUser() {
  creatingUser.value = true
  try {
    await api.createAdminUser({
      username: newUserForm.username.trim(),
      displayName: newUserForm.displayName.trim() || undefined,
      email: newUserForm.email.trim() || undefined,
      password: newUserForm.password || undefined,
      isInstanceAdmin: newUserForm.isInstanceAdmin
    })
    newUserForm.username = ''
    newUserForm.displayName = ''
    newUserForm.email = ''
    newUserForm.password = ''
    newUserForm.isInstanceAdmin = false
    toast.add({ title: '用户已创建（含默认速记本）', color: 'success' })
    users.value = await api.listAdminUsers()
  } catch (err) {
    toast.add({ title: '创建用户失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    creatingUser.value = false
  }
}

async function toggleAdmin(u: AdminUserItem) {
  try {
    await api.updateAdminUser(u.principalId, { isInstanceAdmin: !u.isInstanceAdmin })
    users.value = await api.listAdminUsers()
    toast.add({ title: '已更新管理员权限', color: 'success' })
  } catch (err) {
    toast.add({ title: '操作被拒绝', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function toggleDisabled(u: AdminUserItem) {
  try {
    await api.updateAdminUser(u.principalId, { isDisabled: !u.isDisabled })
    users.value = await api.listAdminUsers()
    toast.add({ title: u.isDisabled ? '已恢复启用' : '已停用并吊销会话', color: 'neutral' })
  } catch (err) {
    toast.add({ title: '操作被拒绝', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

async function handleCreateInvite() {
  creatingInvite.value = true
  try {
    const created = await api.createInvite({
      note: newInviteForm.note.trim() || undefined,
      maxUses: Number(newInviteForm.maxUses) || 1,
      expiresInDays: Number(newInviteForm.expiresInDays) || 7
    })
    revealedInvite.value = created.plainTextCode
    newInviteForm.note = ''
    invites.value = await api.listInvites()
  } catch (err) {
    toast.add({ title: '生成邀请码失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    creatingInvite.value = false
  }
}

async function handleRevokeInvite(id: string) {
  try {
    await api.revokeInvite(id)
    invites.value = await api.listInvites()
  } catch (err) {
    toast.add({ title: '作废失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  }
}

const overrideItems = [
  { label: '继承全局', value: 'inherit' },
  { label: '强制允许', value: 'allow' },
  { label: '强制关闭', value: 'deny' }
]
</script>

<template>
  <div class="min-h-dvh bg-default pb-safe-4">
    <header class="sticky top-0 z-10 border-b border-default bg-default/90 pt-safe backdrop-blur">
      <div class="flex h-13 items-center justify-between gap-2 px-4 sm:px-6">
        <div class="flex items-center gap-2 sm:gap-3 min-w-0">
          <UButton
            size="xs"
            color="neutral"
            variant="ghost"
            icon="i-lucide-arrow-left"
            aria-label="返回工作台"
            class="shrink-0"
            @click="router.push('/')"
          >
            <span class="hidden sm:inline">返回工作台</span>
          </UButton>
          <span class="text-sm font-semibold text-default truncate">实例超管后台</span>
        </div>
        <UButton size="xs" color="neutral" variant="ghost" icon="i-lucide-user-cog" label="账号与安全" class="shrink-0" @click="router.push('/settings/account')" />
      </div>
    </header>

    <main class="mx-auto max-w-5xl space-y-6 px-4 py-6 sm:px-6">
      <div v-if="loading" class="space-y-4">
        <USkeleton class="h-32 w-full" />
        <USkeleton class="h-48 w-full" />
      </div>

      <div v-else-if="forbidden" class="rounded-xl border border-error/40 bg-error/10 p-8 text-center space-y-3">
        <UIcon name="i-lucide-shield-off" class="mx-auto size-9 text-error" />
        <h1 class="text-base font-semibold text-default">无权访问超管后台</h1>
        <p class="text-xs text-muted">此区域仅对实例级超级管理员开放。</p>
        <UButton size="sm" color="neutral" variant="soft" label="返回工作台" @click="router.push('/')" />
      </div>

      <template v-else-if="settings">
        <!-- 注册与建号策略 -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <div class="flex flex-wrap items-center justify-between gap-3">
            <div>
              <h2 class="text-sm font-semibold text-default">注册与建号策略</h2>
              <p class="text-xs text-muted">修改后立即写入数据库并生效，无需重启后端。</p>
            </div>
            <UButton size="sm" color="primary" :loading="savingSettings" label="保存策略" class="shrink-0" @click="handleSaveSettings" />
          </div>

          <div class="grid gap-4 sm:grid-cols-2">
            <div class="flex items-center justify-between rounded-lg border border-default bg-default px-4 py-3">
              <div>
                <div class="text-xs font-medium text-default">开放本地自助注册</div>
                <div class="text-xs text-muted">允许匿名访问者通过用户名密码创建账号</div>
              </div>
              <USwitch v-model="settings.allowLocalRegistration" />
            </div>

            <div class="flex items-center justify-between rounded-lg border border-default bg-default px-4 py-3">
              <div>
                <div class="text-xs font-medium text-default">允许 OIDC 首次登录建号</div>
                <div class="text-xs text-muted">未绑定的外部身份是否可自主新建本地用户</div>
              </div>
              <USwitch v-model="settings.allowOidcCreateUser" />
            </div>
          </div>

          <div v-if="settings.configuredProviders.length > 0" class="space-y-2.5 pt-2">
            <h3 class="text-xs font-medium text-muted">OIDC 提供方细粒度策略（凭据仍由部署配置静态托管，此处不回传密钥）</h3>
            <div
              v-for="p in settings.configuredProviders"
              :key="p.key"
              class="grid gap-3 rounded-lg border border-default bg-default p-4 sm:grid-cols-12 items-end"
            >
              <div class="sm:col-span-3">
                <div class="text-xs font-medium text-default">{{ p.displayName }} <span class="font-mono text-muted">({{ p.key }})</span></div>
                <div class="text-xs text-muted truncate">{{ p.authority }}</div>
              </div>
              <div class="sm:col-span-3">
                <UFormField label="建号覆盖">
                  <USelect v-model="providerDraft[p.key]!.allowCreateUserOverride" :items="overrideItems" size="xs" class="w-full" />
                </UFormField>
              </div>
              <div class="sm:col-span-4">
                <UFormField label="允许用户组（逗号分隔）">
                  <UInput v-model="providerDraft[p.key]!.allowedGroupsText" size="xs" placeholder="留空表示不限制" class="w-full" />
                </UFormField>
              </div>
              <div class="sm:col-span-2 flex items-center gap-2 pb-1">
                <UCheckbox v-model="providerDraft[p.key]!.requireInvite" label="需邀请码" size="sm" />
              </div>
            </div>
          </div>
          <p v-else class="text-xs text-muted">当前部署未配置任何 OIDC Provider。</p>
        </section>

        <!-- 邀请码管理 -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <h2 class="text-sm font-semibold text-default">邀请码管理</h2>
          <form class="flex flex-wrap items-end gap-2" @submit.prevent="handleCreateInvite">
            <UFormField label="备注" class="w-full sm:flex-1 sm:min-w-48">
              <UInput v-model="newInviteForm.note" size="sm" placeholder="例如 工程部首批开通" class="w-full" />
            </UFormField>
            <UFormField label="最大次数" class="w-[calc(50%-0.25rem)] sm:w-24">
              <UInput v-model.number="newInviteForm.maxUses" type="number" min="1" size="sm" class="w-full" />
            </UFormField>
            <UFormField label="有效天数" class="w-[calc(50%-0.25rem)] sm:w-24">
              <UInput v-model.number="newInviteForm.expiresInDays" type="number" min="1" size="sm" class="w-full" />
            </UFormField>
            <UButton type="submit" size="sm" color="primary" :loading="creatingInvite" label="生成邀请码" class="w-full sm:w-auto justify-center" />
          </form>

          <div v-if="revealedInvite" class="rounded-md border border-success/40 bg-success/10 p-3 text-xs space-y-1">
            <div class="font-medium text-default">请立即复制保存（明文仅显示这一次）</div>
            <code class="block font-mono text-default">{{ revealedInvite }}</code>
          </div>

          <div class="divide-y divide-default rounded-lg border border-default bg-default">
            <div v-if="invites.length === 0" class="px-4 py-3 text-xs text-muted">暂无邀请码。</div>
            <div v-for="inv in invites" :key="inv.id" class="flex items-center justify-between gap-3 px-4 py-2.5 text-xs">
              <div>
                <span class="font-mono font-medium text-default">{{ inv.codePrefix }}…</span>
                <span class="ml-2 text-muted">{{ inv.note || '无备注' }} · 已用 {{ inv.usedCount }}/{{ inv.maxUses }}</span>
                <span v-if="inv.revokedAt" class="ml-2 text-error">已作废</span>
              </div>
              <UButton v-if="!inv.revokedAt" size="xs" color="error" variant="soft" label="作废" @click="handleRevokeInvite(inv.id)" />
            </div>
          </div>
        </section>

        <!-- 用户管理 -->
        <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
          <h2 class="text-sm font-semibold text-default">用户管理</h2>

          <form class="grid gap-2 sm:grid-cols-6 items-end rounded-lg border border-default bg-default p-3" @submit.prevent="handleCreateUser">
            <UFormField label="用户名" required class="sm:col-span-1">
              <UInput v-model="newUserForm.username" size="xs" class="w-full" />
            </UFormField>
            <UFormField label="显示名" class="sm:col-span-1">
              <UInput v-model="newUserForm.displayName" size="xs" class="w-full" />
            </UFormField>
            <UFormField label="邮箱" class="sm:col-span-1">
              <UInput v-model="newUserForm.email" size="xs" class="w-full" />
            </UFormField>
            <UFormField label="初始密码" class="sm:col-span-1">
              <UInput v-model="newUserForm.password" type="password" size="xs" class="w-full" />
            </UFormField>
            <div class="flex items-center gap-2 pb-1 sm:col-span-1">
              <UCheckbox v-model="newUserForm.isInstanceAdmin" label="超管" size="sm" />
            </div>
            <UButton type="submit" size="xs" color="primary" :loading="creatingUser" label="创建用户" class="sm:col-span-1" />
          </form>

          <div
            tabindex="0"
            role="region"
            aria-label="用户列表"
            class="overflow-x-auto rounded-lg border border-default bg-default focus:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          >
            <table class="w-full text-left text-xs">
              <thead class="border-b border-default bg-elevated/40 text-muted">
                <tr>
                  <th class="px-3 py-2 font-medium">用户</th>
                  <th class="px-3 py-2 font-medium">类型</th>
                  <th class="px-3 py-2 font-medium">认证方式</th>
                  <th class="px-3 py-2 font-medium">状态</th>
                  <th class="px-3 py-2 font-medium text-right">操作</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-default">
                <tr v-for="u in users" :key="u.principalId">
                  <td class="px-3 py-2.5">
                    <div class="font-medium text-default">{{ u.displayName }} <span class="font-mono text-muted">(@{{ u.username }})</span></div>
                    <div class="text-xs text-muted">{{ u.email || '无邮箱' }}</div>
                  </td>
                  <td class="px-3 py-2.5 text-muted">{{ u.kind }}</td>
                  <td class="px-3 py-2.5 text-muted">
                    {{ u.hasPassword ? '密码' : '无密码' }} · {{ u.externalIdentityCount }} 个外部身份
                  </td>
                  <td class="px-3 py-2.5 space-x-1">
                    <UBadge v-if="u.isInstanceAdmin" size="xs" color="primary" variant="soft" label="超管" />
                    <UBadge v-if="u.isDisabled" size="xs" color="error" variant="soft" label="已停用" />
                    <UBadge v-else size="xs" color="success" variant="soft" label="正常" />
                  </td>
                  <td class="px-3 py-2.5 text-right whitespace-nowrap space-x-1.5">
                    <UButton
                      v-if="u.kind === 'Human'"
                      size="xs"
                      color="neutral"
                      variant="soft"
                      :label="u.isInstanceAdmin ? '取消超管' : '设为超管'"
                      @click="toggleAdmin(u)"
                    />
                    <UButton
                      size="xs"
                      :color="u.isDisabled ? 'success' : 'error'"
                      variant="soft"
                      :label="u.isDisabled ? '启用' : '停用'"
                      @click="toggleDisabled(u)"
                    />
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <AdminLinkTypesSection />
      </template>
    </main>
  </div>
</template>
