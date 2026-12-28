<script setup lang="ts">
import type { OidcExchangePendingLinkResult } from '~/types/atlas'
import { authErrorMessage } from '~/utils/signupPolicy'

useHead({
  title: '身份验证 · Noa.Atlas'
})

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const toast = useToast()

const state = ref<'loading' | 'pending' | 'error'>('loading')
const errorMessage = ref<string | null>(null)
const pending = ref<OidcExchangePendingLinkResult | null>(null)
const activeTab = ref<'link' | 'create'>('link')
const submitting = ref(false)
const actionError = ref<string | null>(null)

const linkForm = reactive({
  login: '',
  password: ''
})

const createForm = reactive({
  username: '',
  displayName: '',
  email: '',
  inviteCode: ''
})

const ERROR_TEXT: Record<string, string> = {
  oidc_provider_not_found: '未找到或未启用该 OIDC 提供方。',
  invalid_state: '登录状态校验失败或已过期，请重新发起。',
  invalid_link_state: '绑定请求状态无效，请重新登录后再绑定。',
  missing_code: '外部身份提供方未返回授权码。',
  oidc_token_validation_failed: '外部身份令牌校验失败，请重试。',
  identity_already_linked: '该外部身份已经绑定到其他账号，无法重复绑定。',
  account_disabled: '目标账号已被停用，请联系管理员。',
  oidc_group_not_allowed: '你所在的用户组不在该提供方允许的范围内，无法登录。'
}

onMounted(async () => {
  const errCode = typeof route.query.error === 'string' ? route.query.error : null
  if (errCode) {
    state.value = 'error'
    errorMessage.value = ERROR_TEXT[errCode] ?? `认证失败（${errCode}）`
    return
  }

  const code = typeof route.query.code === 'string' ? route.query.code : null
  if (!code) {
    state.value = 'error'
    errorMessage.value = '缺少一次性交换码，请重新发起登录。'
    return
  }

  try {
    const res = await api.exchangeOidcCode(code)
    if (res.outcome === 'session') {
      toast.add({ title: '已通过外部身份登录', color: 'success' })
      await router.replace('/')
      return
    }
    if (res.outcome === 'linked') {
      toast.add({ title: `已成功绑定 ${res.providerKey}`, color: 'success' })
      await router.replace('/settings/account')
      return
    }

    pending.value = res
    createForm.username = (res.email?.split('@')[0] ?? res.displayName ?? '')
      .toLowerCase()
      .replace(/[^a-z0-9._-]/g, '')
    createForm.displayName = res.displayName ?? ''
    createForm.email = res.email ?? ''
    // 允许建号时默认走「一键创建」，否则回落到绑定已有账号并展示阻断原因
    activeTab.value = res.canCreateUser ? 'create' : 'link'
    state.value = 'pending'
  } catch (err) {
    state.value = 'error'
    errorMessage.value = err instanceof Error ? err.message : '交换登录结果失败'
  }
})

async function submitLinkExisting() {
  if (!pending.value) return
  actionError.value = null
  submitting.value = true
  try {
    await api.linkExistingOidc({
      ticket: pending.value.ticket,
      login: linkForm.login.trim(),
      password: linkForm.password
    })
    toast.add({ title: '已完成账号绑定并登录', color: 'success' })
    await router.replace('/')
  } catch (err) {
    actionError.value = authErrorMessage(err, '绑定失败')
  } finally {
    submitting.value = false
  }
}

async function submitCreateUser() {
  if (!pending.value) return
  actionError.value = null
  submitting.value = true
  try {
    await api.createUserFromOidc({
      ticket: pending.value.ticket,
      username: createForm.username.trim(),
      displayName: createForm.displayName.trim() || undefined,
      email: createForm.email.trim() || undefined,
      inviteCode: createForm.inviteCode.trim() || undefined
    })
    toast.add({ title: '已创建新账号并完成绑定', color: 'success' })
    await router.replace('/')
  } catch (err) {
    actionError.value = authErrorMessage(err, '创建账号失败')
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="flex min-h-dvh flex-col bg-default pt-safe pb-safe-4">
    <div class="flex flex-1 items-center justify-center px-4 py-10 sm:px-6">
      <div class="w-full max-w-md space-y-5 rounded-lg border border-default bg-elevated/40 p-5 sm:p-7 shadow-sm">
      <div v-if="state === 'loading'" class="flex flex-col items-center gap-3 py-8 text-center">
        <UIcon name="i-lucide-loader-circle" class="size-7 animate-spin text-primary" />
        <p class="text-sm text-muted">正在安全校验外部身份...</p>
      </div>

      <div v-else-if="state === 'error'" class="space-y-4 text-center py-4">
        <UIcon name="i-lucide-shield-alert" class="mx-auto size-9 text-error" />
        <h1 class="text-base font-semibold text-default">无法完成身份验证</h1>
        <p class="text-xs text-muted">{{ errorMessage }}</p>
        <div class="flex justify-center gap-2">
          <UButton size="sm" color="primary" label="返回登录" @click="router.replace('/login')" />
          <UButton size="sm" color="neutral" variant="soft" label="前往账号设置" @click="router.replace('/settings/account')" />
        </div>
      </div>

      <template v-else-if="pending">
        <div class="space-y-1">
          <h1 class="text-base font-semibold text-default">此外部身份尚未绑定本地账号</h1>
          <p class="text-xs text-muted">
            为避免账号被错误归属，系统不会按邮箱自动合并。请选择绑定已有账号或创建新账号。
          </p>
        </div>

        <div class="rounded-lg border border-default bg-default px-3.5 py-2.5 text-xs space-y-1">
          <div class="flex justify-between gap-2">
            <span class="text-muted">提供方</span>
            <span class="font-medium text-default">{{ pending.providerDisplayName }}</span>
          </div>
          <div class="flex justify-between gap-2">
            <span class="text-muted">外部标识</span>
            <span class="font-mono text-default truncate max-w-[240px]">{{ pending.subject }}</span>
          </div>
          <div v-if="pending.email" class="flex justify-between gap-2">
            <span class="text-muted">声明邮箱</span>
            <span class="text-default">{{ pending.email }}</span>
          </div>
        </div>

        <div class="grid grid-cols-2 gap-1 rounded-lg bg-default p-1 border border-default">
          <UButton
            size="xs"
            :color="activeTab === 'link' ? 'primary' : 'neutral'"
            :variant="activeTab === 'link' ? 'solid' : 'ghost'"
            label="绑定已有账号"
            block
            @click="() => { activeTab = 'link'; actionError = null }"
          />
          <UButton
            size="xs"
            :color="activeTab === 'create' ? 'primary' : 'neutral'"
            :variant="activeTab === 'create' ? 'solid' : 'ghost'"
            label="创建新账号"
            block
            @click="() => { activeTab = 'create'; actionError = null }"
          />
        </div>

        <div
          v-if="actionError"
          class="rounded-md border border-error/40 bg-error/10 px-3 py-2 text-xs text-error"
          role="alert"
        >
          {{ actionError }}
        </div>

        <form v-if="activeTab === 'link'" class="space-y-3.5" @submit.prevent="submitLinkExisting">
          <UFormField label="已有本地用户名或邮箱" required>
            <UInput v-model="linkForm.login" autocomplete="username" class="w-full" />
          </UFormField>
          <UFormField label="本地账号密码" required description="绑定必须现场验证目标账号密码">
            <UInput v-model="linkForm.password" type="password" autocomplete="current-password" class="w-full" />
          </UFormField>
          <UButton type="submit" color="primary" block :loading="submitting" label="验证并绑定" />
        </form>

        <div v-else-if="!pending.canCreateUser" class="rounded-lg border border-warning/40 bg-warning/10 p-4 text-xs space-y-2">
          <div class="font-medium text-default">当前策略不允许通过此身份直接建号</div>
          <p class="text-muted">{{ pending.createUserBlockedReason || '请联系实例管理员开通策略，或切换为绑定已有账号。' }}</p>
        </div>

        <form v-else class="space-y-3.5" @submit.prevent="submitCreateUser">
          <p class="text-xs text-muted">
            已根据外部身份预填信息，确认后将创建本地账号及专属个人工作区{{ pending.requireInvite ? '（需要邀请码）' : '' }}。
          </p>
          <UFormField label="用户名" required>
            <UInput v-model="createForm.username" class="w-full" />
          </UFormField>
          <UFormField label="显示名">
            <UInput v-model="createForm.displayName" class="w-full" />
          </UFormField>
          <UFormField label="邮箱">
            <UInput v-model="createForm.email" type="email" class="w-full" />
          </UFormField>
          <UFormField v-if="pending.requireInvite" label="邀请码" required>
            <UInput v-model="createForm.inviteCode" placeholder="请输入有效邀请码" class="w-full" />
          </UFormField>
          <UButton type="submit" color="primary" block :loading="submitting" label="创建并绑定" />
        </form>
      </template>
      </div>
    </div>
  </div>
</template>
