<script setup lang="ts">
import type { AdminUserItem } from '~/types/atlas'

useHead({
  title: '用户管理 · 超管后台 · Noa.Atlas'
})

const router = useRouter()
const api = useAtlasApi()
const ws = useAtlasWorkspace()
const toast = useToast()

const loading = ref(false)
const users = ref<AdminUserItem[]>([])

const newUserForm = reactive({
  username: '',
  displayName: '',
  email: '',
  password: '',
  isInstanceAdmin: false
})
const creatingUser = ref(false)

async function loadUsers() {
  if (!ws.meta.value.me?.isInstanceAdmin) return
  loading.value = true
  try {
    users.value = await api.listAdminUsers()
  } catch (err) {
    if (err instanceof Error && 'status' in err && (err as { status: number }).status === 401) {
      await router.replace('/login?redirect=/admin/users')
      return
    }
    toast.add({ title: '加载用户列表失败', description: err instanceof Error ? err.message : '未知错误', color: 'error' })
  } finally {
    loading.value = false
  }
}

watch(
  () => [ws.meta.value.loaded, ws.meta.value.me?.isInstanceAdmin] as const,
  ([loaded, isAdmin]) => {
    if (loaded && isAdmin) {
      void loadUsers()
    }
  },
  { immediate: true }
)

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
</script>

<template>
  <AdminSettingsShell title="用户管理">
    <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
      <div>
        <h2 class="text-sm font-semibold text-default">创建用户</h2>
        <p class="mt-0.5 text-xs text-muted">新建本地用户时会自动分配默认个人速记本。</p>
      </div>

      <form class="grid items-end gap-3 rounded-lg border border-default bg-default p-4 sm:grid-cols-6" @submit.prevent="handleCreateUser">
        <UFormField label="用户名" required class="sm:col-span-1">
          <UInput v-model="newUserForm.username" size="xs" :ui="{ base: 'text-base sm:text-xs' }" class="w-full" />
        </UFormField>
        <UFormField label="显示名" class="sm:col-span-1">
          <UInput v-model="newUserForm.displayName" size="xs" :ui="{ base: 'text-base sm:text-xs' }" class="w-full" />
        </UFormField>
        <UFormField label="邮箱" class="sm:col-span-1">
          <UInput v-model="newUserForm.email" size="xs" :ui="{ base: 'text-base sm:text-xs' }" class="w-full" />
        </UFormField>
        <UFormField label="初始密码" class="sm:col-span-1">
          <UInput v-model="newUserForm.password" type="password" size="xs" :ui="{ base: 'text-base sm:text-xs' }" class="w-full" />
        </UFormField>
        <div class="flex items-center gap-2 pb-1 sm:col-span-1">
          <UCheckbox v-model="newUserForm.isInstanceAdmin" label="超管" size="sm" />
        </div>
        <UButton type="submit" size="xs" color="primary" :loading="creatingUser" label="创建用户" class="justify-center sm:col-span-1" />
      </form>
    </section>

    <section class="rounded-xl border border-default bg-elevated/30 p-5 space-y-4">
      <div class="flex items-center gap-2">
        <h2 class="text-sm font-semibold text-default">用户列表</h2>
        <UBadge color="neutral" variant="subtle" size="xs" class="tabular-nums">{{ users.length }}</UBadge>
      </div>

      <div v-if="loading && users.length === 0" class="space-y-2">
        <USkeleton class="h-12 w-full rounded-lg" />
        <USkeleton class="h-12 w-full rounded-lg" />
      </div>

      <div
        v-else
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
                <div class="font-medium text-default">
                  {{ u.displayName }} <span class="font-mono text-muted">(@{{ u.username }})</span>
                </div>
                <div class="text-xs text-muted">{{ u.email || '无邮箱' }}</div>
              </td>
              <td class="px-3 py-2.5 text-muted">{{ u.kind }}</td>
              <td class="px-3 py-2.5 text-muted">
                {{ u.hasPassword ? '密码' : '无密码' }} · {{ u.externalIdentityCount }} 个外部身份
              </td>
              <td class="px-3 py-2.5 space-x-1 whitespace-nowrap">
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
  </AdminSettingsShell>
</template>
