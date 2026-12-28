<script setup lang="ts">
import type { PublicAuthConfig } from '~/types/atlas'
import { authErrorMessage, resolveLoginRegistrationView } from '~/utils/signupPolicy'

useHead({
  title: '登录 · Noa.Atlas'
})

const api = useAtlasApi()
const router = useRouter()
const route = useRoute()
const toast = useToast()

const NOA_QUOTES = [
  '请多多指教，老师……在各种方面，是的。',
  '要和我一起前往，合理与理性的世界吗？',
  '啊，请不用在意。我只是在观察罢了。',
  '我想要将老师的一切，都留在记录里。',
  '为了记录老师的日常，研讨会书记生盐诺亚前来报到。'
] as const

const quoteIndex = ref(0)
const currentQuote = computed(() => NOA_QUOTES[quoteIndex.value] ?? NOA_QUOTES[0])

function nextQuote() {
  quoteIndex.value = (quoteIndex.value + 1) % NOA_QUOTES.length
}

const authConfig = ref<PublicAuthConfig | null>(null)
const loadingConfig = ref(true)
const mode = ref<'login' | 'register'>('login')
const submitting = ref(false)
const errorMsg = ref<string | null>(null)

const loginForm = reactive({
  login: '',
  password: ''
})

const registerForm = reactive({
  username: '',
  displayName: '',
  email: '',
  password: '',
  inviteCode: ''
})

const registrationView = computed(() => resolveLoginRegistrationView(authConfig.value?.localRegistrationPolicy))

const redirectTarget = computed(() => {
  const raw = typeof route.query.redirect === 'string' ? route.query.redirect : '/'
  return raw.startsWith('/') && !raw.startsWith('//') ? raw : '/'
})

async function loadConfig() {
  loadingConfig.value = true
  try {
    authConfig.value = await api.getAuthConfig()
    if (authConfig.value.needsSetup) {
      api.authClient.clearSession()
      await router.replace('/setup')
      return
    }
    if (api.authClient.hasStoredRefreshToken()) {
      const status = await api.authClient.ensureFreshSession()
      if (status === 'refreshed') {
        await router.replace(redirectTarget.value)
        return
      }
    }
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : '无法加载认证配置'
  } finally {
    loadingConfig.value = false
  }
}

onMounted(() => {
  quoteIndex.value = Math.floor(Math.random() * NOA_QUOTES.length)
  void loadConfig()
})

async function handleLogin() {
  errorMsg.value = null
  submitting.value = true
  try {
    await api.login({
      login: loginForm.login.trim(),
      password: loginForm.password
    })
    toast.add({ title: '登录成功', color: 'success' })
    await router.replace(redirectTarget.value)
  } catch (err) {
    errorMsg.value = authErrorMessage(err, '登录失败')
  } finally {
    submitting.value = false
  }
}

async function handleRegister() {
  errorMsg.value = null
  if (registrationView.value.requireInviteCode && !registerForm.inviteCode.trim()) {
    errorMsg.value = '当前仅限受邀注册，请填写邀请码。'
    return
  }
  submitting.value = true
  try {
    await api.register({
      username: registerForm.username.trim(),
      displayName: registerForm.displayName.trim() || undefined,
      email: registerForm.email.trim() || undefined,
      password: registerForm.password,
      inviteCode: registrationView.value.requireInviteCode ? registerForm.inviteCode.trim() : undefined
    })
    toast.add({ title: '账号已创建并登录', color: 'success' })
    await router.replace(redirectTarget.value)
  } catch (err) {
    errorMsg.value = authErrorMessage(err, '注册失败')
  } finally {
    submitting.value = false
  }
}

function startOidc(providerKey: string) {
  const returnUrl = `${window.location.origin}/auth/oidc/callback`
  window.location.href = api.buildOidcLoginUrl(providerKey, returnUrl)
}
</script>

<template>
  <div class="flex min-h-dvh flex-col bg-default pt-safe pb-safe-4">
    <div class="flex flex-1 items-center justify-center px-4 py-10 sm:px-6">
      <div class="w-full max-w-md space-y-6 rounded-lg border border-default bg-elevated/40 p-5 sm:p-7 shadow-sm">
      <div class="flex items-center gap-3">
        <div class="flex size-9 items-center justify-center rounded-lg bg-primary text-sm font-bold text-inverted">
          NA
        </div>
        <div>
          <h1 class="text-lg font-semibold text-default">Noa.Atlas</h1>
          <p
            class="text-xs text-muted cursor-pointer select-none transition-colors hover:text-default"
            title="点击切换台词"
            @click="nextQuote"
          >
            {{ currentQuote }}
          </p>
        </div>
      </div>

      <div
        v-if="registrationView.showRegisterTab"
        class="grid grid-cols-2 gap-1 rounded-lg bg-default p-1 border border-default"
      >
        <UButton
          size="xs"
          :color="mode === 'login' ? 'primary' : 'neutral'"
          :variant="mode === 'login' ? 'solid' : 'ghost'"
          label="登录"
          block
          @click="() => { mode = 'login'; errorMsg = null }"
        />
        <UButton
          size="xs"
          :color="mode === 'register' ? 'primary' : 'neutral'"
          :variant="mode === 'register' ? 'solid' : 'ghost'"
          :label="registrationView.registerTabLabel"
          block
          @click="() => { mode = 'register'; errorMsg = null }"
        />
      </div>

      <div
        v-if="errorMsg"
        class="rounded-md border border-error/40 bg-error/10 px-3 py-2 text-xs text-error"
        role="alert"
      >
        {{ errorMsg }}
      </div>

      <form v-if="mode === 'login' || !registrationView.showRegisterTab" class="space-y-4" @submit.prevent="handleLogin">
        <UFormField label="用户名或邮箱" required>
          <UInput
            v-model="loginForm.login"
            autocomplete="username"
            placeholder="请输入用户名或邮箱"
            class="w-full"
          />
        </UFormField>

        <UFormField label="密码" required>
          <UInput
            v-model="loginForm.password"
            type="password"
            autocomplete="current-password"
            placeholder="请输入密码"
            class="w-full"
          />
        </UFormField>

        <UButton
          type="submit"
          color="primary"
          block
          :loading="submitting"
          label="登录"
        />
      </form>

      <form v-else class="space-y-3.5" @submit.prevent="handleRegister">
        <UFormField label="用户名" required>
          <UInput
            v-model="registerForm.username"
            autocomplete="username"
            placeholder="如 alice"
            class="w-full"
          />
        </UFormField>

        <UFormField label="显示名">
          <UInput
            v-model="registerForm.displayName"
            placeholder="可选，默认同用户名"
            class="w-full"
          />
        </UFormField>

        <UFormField label="邮箱">
          <UInput
            v-model="registerForm.email"
            type="email"
            autocomplete="email"
            placeholder="可选"
            class="w-full"
          />
        </UFormField>

        <UFormField
          v-if="registrationView.requireInviteCode"
          label="邀请码"
          required
          description="当前仅限受邀注册，请向实例管理员索取邀请码"
        >
          <UInput
            v-model="registerForm.inviteCode"
            autocomplete="off"
            placeholder="请输入邀请码"
            class="w-full"
          />
        </UFormField>

        <UFormField label="密码" required description="至少 8 位">
          <UInput
            v-model="registerForm.password"
            type="password"
            autocomplete="new-password"
            class="w-full"
          />
        </UFormField>

        <UButton
          type="submit"
          color="primary"
          block
          :loading="submitting"
          label="注册并登录"
        />
      </form>

      <template v-if="!loadingConfig && authConfig && authConfig.oidcProviders.length > 0">
        <div class="relative flex items-center py-1">
          <div class="flex-grow border-t border-default" />
          <span class="mx-3 shrink text-xs text-muted">或通过外部身份继续</span>
          <div class="flex-grow border-t border-default" />
        </div>

        <div class="space-y-2">
          <UButton
            v-for="provider in authConfig.oidcProviders"
            :key="provider.key"
            block
            color="neutral"
            variant="outline"
            icon="i-lucide-key-round"
            :label="`使用 ${provider.displayName} 继续`"
            @click="startOidc(provider.key)"
          />
        </div>
      </template>

      <p
        v-if="!loadingConfig && authConfig && registrationView.disabledHint"
        class="text-center text-xs text-muted"
      >
        {{ registrationView.disabledHint }}
      </p>
      </div>
    </div>
  </div>
</template>
