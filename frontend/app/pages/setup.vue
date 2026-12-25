<script setup lang="ts">
import type { PublicAuthConfig } from '~/types/atlas'
import { deriveWorkspaceSlug, validateSetupInput } from '~/utils/oobe'

useHead({
  title: '初始化实例 · Noa.Atlas'
})

const api = useAtlasApi()
const router = useRouter()
const toast = useToast()

const authConfig = ref<PublicAuthConfig | null>(null)
const loadingConfig = ref(true)
const loadError = ref<string | null>(null)
const submitting = ref(false)
const errorMsg = ref<string | null>(null)
const slugManuallyEdited = ref(false)

const form = reactive({
  setupToken: '',
  username: '',
  displayName: '',
  email: '',
  password: '',
  confirmPassword: '',
  workspaceName: 'Default Workspace',
  workspaceSlug: 'default',
  allowLocalRegistration: false,
  allowOidcCreateUser: false
})

watch(
  () => form.workspaceName,
  (nextName) => {
    if (!slugManuallyEdited.value) {
      form.workspaceSlug = deriveWorkspaceSlug(nextName)
    }
  }
)

function onSlugInput() {
  slugManuallyEdited.value = true
}

function hasExistingSession(): boolean {
  const snap = api.authClient.snapshot()
  return Boolean(
    snap.accessToken
    || api.authClient.hasStoredRefreshToken()
    || api.activePrincipalId.value
  )
}

async function loadConfig() {
  loadingConfig.value = true
  loadError.value = null
  try {
    const config = await api.getAuthConfig()
    authConfig.value = config
    if (!config.needsSetup) {
      await router.replace(hasExistingSession() ? '/' : '/login')
    }
  } catch (err) {
    loadError.value = err instanceof Error ? err.message : '无法加载实例状态'
  } finally {
    loadingConfig.value = false
  }
}

onMounted(() => {
  void loadConfig()
})

async function handleSubmit() {
  errorMsg.value = null
  const validationError = validateSetupInput({
    username: form.username,
    email: form.email,
    password: form.password,
    confirmPassword: form.confirmPassword,
    workspaceName: form.workspaceName,
    workspaceSlug: form.workspaceSlug,
    setupTokenRequired: Boolean(authConfig.value?.setupTokenRequired),
    setupToken: form.setupToken
  })

  if (validationError) {
    errorMsg.value = validationError
    return
  }

  submitting.value = true
  try {
    await api.completeSetup({
      username: form.username.trim(),
      displayName: form.displayName.trim() || null,
      email: form.email.trim() || null,
      password: form.password,
      workspaceName: form.workspaceName.trim(),
      workspaceSlug: form.workspaceSlug.trim().toLowerCase(),
      allowLocalRegistration: form.allowLocalRegistration,
      allowOidcCreateUser: form.allowOidcCreateUser,
      setupToken: authConfig.value?.setupTokenRequired ? form.setupToken.trim() : undefined
    })
    toast.add({ title: '实例初始化完成', color: 'success' })
    await router.replace('/')
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : '初始化失败'
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="flex min-h-dvh flex-col bg-default pt-safe pb-safe-4">
    <div class="flex flex-1 items-center justify-center px-4 py-10 sm:px-6">
      <div class="w-full max-w-lg rounded-xl border border-default bg-elevated/40 p-5 sm:p-7 shadow-sm">
        <div class="flex items-center gap-3 pb-5 border-b border-default">
          <div class="flex size-9 shrink-0 items-center justify-center rounded-lg bg-primary text-sm font-bold text-white">
            NA
          </div>
          <div class="min-w-0">
            <h1 class="text-lg font-semibold text-default">初始化 Noa.Atlas</h1>
            <p class="text-xs text-muted">创建首个管理员账号与默认工作空间</p>
          </div>
        </div>

        <div v-if="loadingConfig" class="space-y-4 py-6" aria-busy="true">
          <div class="h-4 w-1/3 rounded bg-muted/40 animate-pulse" />
          <div class="h-9 w-full rounded bg-muted/30 animate-pulse" />
          <div class="h-9 w-full rounded bg-muted/30 animate-pulse" />
          <div class="h-4 w-2/5 rounded bg-muted/40 animate-pulse" />
          <div class="h-9 w-full rounded bg-muted/30 animate-pulse" />
        </div>

        <div v-else-if="loadError" class="space-y-4 py-6">
          <div
            class="rounded-md border border-error/40 bg-error/10 px-3 py-2 text-xs text-error"
            role="alert"
          >
            {{ loadError }}
          </div>
          <UButton
            color="neutral"
            variant="outline"
            label="重新加载"
            block
            @click="loadConfig"
          />
        </div>

        <form
          v-else-if="authConfig?.needsSetup"
          class="divide-y divide-default"
          @submit.prevent="handleSubmit"
        >
          <div v-if="errorMsg" class="py-4">
            <div
              class="rounded-md border border-error/40 bg-error/10 px-3 py-2 text-xs text-error"
              role="alert"
            >
              {{ errorMsg }}
            </div>
          </div>

          <section v-if="authConfig.setupTokenRequired" class="space-y-3 py-5">
            <h2 class="text-sm font-medium text-default">初始化口令</h2>
            <UFormField label="Setup Token" required>
              <UInput
                v-model="form.setupToken"
                type="password"
                autocomplete="off"
                placeholder="请输入初始化口令"
                class="w-full"
              />
            </UFormField>
          </section>

          <section class="space-y-3.5 py-5">
            <h2 class="text-sm font-medium text-default">管理员账号</h2>

            <div class="grid grid-cols-1 gap-3.5 sm:grid-cols-2">
              <UFormField label="用户名" required>
                <UInput
                  v-model="form.username"
                  autocomplete="username"
                  placeholder="admin"
                  class="w-full"
                />
              </UFormField>

              <UFormField label="显示名称">
                <UInput
                  v-model="form.displayName"
                  placeholder="默认与用户名相同"
                  class="w-full"
                />
              </UFormField>
            </div>

            <UFormField label="邮箱">
              <UInput
                v-model="form.email"
                type="email"
                autocomplete="email"
                placeholder="可选"
                class="w-full"
              />
            </UFormField>

            <div class="grid grid-cols-1 gap-3.5 sm:grid-cols-2">
              <UFormField label="密码" required description="至少 8 位">
                <UInput
                  v-model="form.password"
                  type="password"
                  autocomplete="new-password"
                  class="w-full"
                />
              </UFormField>

              <UFormField label="确认密码" required>
                <UInput
                  v-model="form.confirmPassword"
                  type="password"
                  autocomplete="new-password"
                  class="w-full"
                />
              </UFormField>
            </div>
          </section>

          <section class="space-y-3.5 py-5">
            <h2 class="text-sm font-medium text-default">初始工作空间</h2>

            <div class="grid grid-cols-1 gap-3.5 sm:grid-cols-2">
              <UFormField label="工作空间名称" required>
                <UInput
                  v-model="form.workspaceName"
                  placeholder="Default Workspace"
                  class="w-full"
                />
              </UFormField>

              <UFormField label="工作空间标识（Slug）" required>
                <UInput
                  v-model="form.workspaceSlug"
                  placeholder="default"
                  class="w-full"
                  @update:model-value="onSlugInput"
                />
              </UFormField>
            </div>
          </section>

          <section class="space-y-3.5 py-5">
            <h2 class="text-sm font-medium text-default">注册策略</h2>

            <div class="flex items-center justify-between gap-4">
              <div class="min-w-0">
                <p class="text-sm text-default">开放本地账号注册</p>
                <p class="text-xs text-muted">允许访客在登录页自行创建普通账号</p>
              </div>
              <USwitch v-model="form.allowLocalRegistration" />
            </div>

            <div class="flex items-center justify-between gap-4">
              <div class="min-w-0">
                <p class="text-sm text-default">允许 OIDC 自动建号</p>
                <p class="text-xs text-muted">外部身份首次登录时可创建新本地账号</p>
              </div>
              <USwitch v-model="form.allowOidcCreateUser" />
            </div>
          </section>

          <div class="pt-5">
            <UButton
              type="submit"
              color="primary"
              block
              :loading="submitting"
              label="完成初始化"
            />
          </div>
        </form>
      </div>
    </div>
  </div>
</template>
