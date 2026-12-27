<script setup lang="ts">
import type { CliAuthApproveResponse, CliAuthRequestInfo } from '~/types/atlas'
import { AtlasApiError } from '~/utils/authClient'

useHead({
  title: '授权 CLI · Noa.Atlas'
})

const route = useRoute()
const router = useRouter()
const api = useAtlasApi()
const toast = useToast()

const requestId = computed(() => {
  const raw = route.query.request_id
  return typeof raw === 'string' ? raw.trim() : ''
})

const pageState = ref<'loading' | 'ready' | 'approved' | 'denied' | 'error'>('loading')
const errorMessage = ref<string | null>(null)
const authInfo = ref<CliAuthRequestInfo | null>(null)
const approved = ref<CliAuthApproveResponse | null>(null)
const submitting = ref(false)
const copied = ref(false)
const asAiCoAuthor = ref(true)
const coAuthorName = ref('AI Agent')

function redirectToLogin() {
  const target = route.fullPath || '/cli/authorize'
  void router.replace({
    path: '/login',
    query: { redirect: target }
  })
}

async function loadRequest() {
  if (!requestId.value) {
    pageState.value = 'error'
    errorMessage.value = '缺少 request_id 参数，请在终端重新运行 atlas auth login。'
    return
  }

  pageState.value = 'loading'
  try {
    if (api.authClient.hasStoredRefreshToken()) {
      const status = await api.authClient.ensureFreshSession()
      if (status === 'unauthorized') {
        redirectToLogin()
        return
      }
      if (status === 'transient') {
        pageState.value = 'error'
        errorMessage.value = '认证服务暂时不可用，请稍后刷新重试。'
        return
      }
    } else if (!api.authClient.snapshot().accessToken) {
      redirectToLogin()
      return
    }

    const info = await api.getCliAuthRequest(requestId.value)
    authInfo.value = info
    if (info.coAuthorName) {
      asAiCoAuthor.value = true
      coAuthorName.value = info.coAuthorName
    }
    if (info.status !== 'pending') {
      pageState.value = 'error'
      errorMessage.value = '该授权请求已处理或已失效，请在终端重新发起。'
      return
    }
    pageState.value = 'ready'
  } catch (err) {
    if (err instanceof AtlasApiError && err.status === 401) {
      redirectToLogin()
      return
    }
    pageState.value = 'error'
    errorMessage.value = err instanceof Error ? err.message : '加载授权请求失败'
  }
}

onMounted(() => {
  void loadRequest()
})

async function handleApprove() {
  if (!requestId.value) return
  submitting.value = true
  errorMessage.value = null
  try {
    const chosenCoAuthor = asAiCoAuthor.value ? (coAuthorName.value.trim() || 'AI Agent') : null
    const res = await api.approveCliAuthRequest(requestId.value, chosenCoAuthor)
    approved.value = res
    pageState.value = 'approved'

    if (res.mode === 'callback' && res.callbackUrl && res.callbackUrl.startsWith('http://127.0.0.1:')) {
      window.location.href = res.callbackUrl
    }
  } catch (err) {
    if (err instanceof AtlasApiError && err.status === 401) {
      redirectToLogin()
      return
    }
    errorMessage.value = err instanceof Error ? err.message : '授权失败'
    pageState.value = 'error'
  } finally {
    submitting.value = false
  }
}

async function handleDeny() {
  if (!requestId.value) return
  submitting.value = true
  try {
    await api.denyCliAuthRequest(requestId.value)
    pageState.value = 'denied'
  } catch (err) {
    errorMessage.value = err instanceof Error ? err.message : '操作失败'
    pageState.value = 'error'
  } finally {
    submitting.value = false
  }
}

async function copyCode() {
  if (!approved.value?.code) return
  try {
    await navigator.clipboard.writeText(approved.value.code)
    copied.value = true
    toast.add({ title: '已复制授权码', color: 'success' })
    setTimeout(() => {
      copied.value = false
    }, 2000)
  } catch {
    toast.add({ title: '复制失败，请手动选中复制', color: 'warning' })
  }
}
</script>

<template>
  <div class="flex min-h-dvh flex-col bg-default pt-safe pb-safe-4">
    <div class="flex flex-1 items-center justify-center px-4 py-10 sm:px-6">
      <div class="w-full max-w-md space-y-6 rounded-xl border border-default bg-elevated/40 p-5 sm:p-7 shadow-sm">
      <div class="flex items-center gap-3">
        <div class="flex size-9 items-center justify-center rounded-lg bg-primary text-sm font-bold text-inverted">
          NA
        </div>
        <div>
          <h1 class="text-lg font-semibold text-default">CLI 登录授权</h1>
          <p class="text-xs text-muted">Noa.Atlas 终端访问确认</p>
        </div>
      </div>

      <div v-if="pageState === 'loading'" class="flex flex-col items-center gap-3 py-8 text-center">
        <UIcon name="i-lucide-loader-circle" class="size-7 animate-spin text-primary" />
        <p class="text-sm text-muted">正在校验授权请求...</p>
      </div>

      <div v-else-if="pageState === 'error'" class="space-y-4 py-2 text-center">
        <UIcon name="i-lucide-shield-alert" class="mx-auto size-9 text-error" />
        <h2 class="text-base font-semibold text-default">无法继续授权</h2>
        <p class="text-xs text-muted">{{ errorMessage }}</p>
        <div class="flex justify-center gap-2 pt-2">
          <UButton size="sm" color="neutral" variant="soft" label="返回工作台" @click="router.replace('/')" />
        </div>
      </div>

      <div v-else-if="pageState === 'denied'" class="space-y-4 py-2 text-center">
        <UIcon name="i-lucide-x-circle" class="mx-auto size-9 text-muted" />
        <h2 class="text-base font-semibold text-default">已拒绝本次 CLI 授权</h2>
        <p class="text-xs text-muted">未向终端签发任何令牌，你可以安全关闭此页面。</p>
      </div>

      <div v-else-if="pageState === 'approved' && approved" class="space-y-4">
        <div class="flex flex-col items-center gap-2 text-center">
          <UIcon name="i-lucide-check-circle-2" class="size-9 text-success" />
          <h2 class="text-base font-semibold text-default">授权已确认</h2>
        </div>

        <template v-if="approved.mode === 'manual'">
          <p class="text-xs text-muted">
            请复制下方一次性授权码并粘贴回终端（60 秒内有效，仅可使用一次）：
          </p>
          <div class="rounded-lg border border-default bg-default p-3">
            <code class="block break-all font-mono text-xs text-default select-all">{{ approved.code }}</code>
          </div>
          <UButton
            block
            color="primary"
            :icon="copied ? 'i-lucide-check' : 'i-lucide-copy'"
            :label="copied ? '已复制' : '复制授权码'"
            @click="copyCode"
          />
        </template>

        <template v-else>
          <p class="text-center text-xs text-muted">
            正在跳转回本地终端完成登录... 如果浏览器没有自动跳转，可以关闭此窗口并查看终端状态。
          </p>
        </template>
      </div>

      <template v-else-if="pageState === 'ready' && authInfo">
        <p class="text-sm text-default">
          以下终端客户端请求以你当前的账号身份登录 Noa.Atlas：
        </p>

        <div class="space-y-2 rounded-lg border border-default bg-default px-4 py-3 text-xs">
          <div class="flex justify-between gap-2">
            <span class="text-muted">客户端</span>
            <span class="font-medium text-default">{{ authInfo.clientName }}</span>
          </div>
          <div class="flex justify-between gap-2">
            <span class="text-muted">回调方式</span>
            <span class="text-default">
              {{ authInfo.mode === 'callback' ? '本地回调（127.0.0.1）' : '手动复制授权码（--no-browser）' }}
            </span>
          </div>
          <div v-if="authInfo.redirectUri" class="flex justify-between gap-2">
            <span class="text-muted">回调地址</span>
            <span class="max-w-[240px] truncate font-mono text-default">{{ authInfo.redirectUri }}</span>
          </div>
          <div class="flex justify-between gap-2">
            <span class="text-muted">授权范围</span>
            <span class="text-default">完整用户会话（可在账号设置中随时吊销）</span>
          </div>
        </div>

        <div class="rounded-lg border border-default bg-default px-4 py-3 space-y-2.5">
          <label class="flex items-start gap-2.5 cursor-pointer select-none">
            <input
              v-model="asAiCoAuthor"
              type="checkbox"
              class="mt-0.5 size-4 rounded border-default accent-primary"
            >
            <div class="space-y-0.5">
              <div class="text-xs font-medium text-default">
                标记此终端为 AI 协同执行（Co-Authored-By）
              </div>
              <p class="text-xs text-muted">
                权限仍完全沿用你的账号，但该 CLI 产生的任务变更与评论将自动标注 AI 协同归属。
              </p>
            </div>
          </label>

          <div v-if="asAiCoAuthor" class="pl-6">
            <UInput
              v-model="coAuthorName"
              size="sm"
              placeholder="Agent 名称（如 Antigravity / Claude Code）"
              :maxlength="64"
            />
          </div>
        </div>

        <p class="text-xs text-muted">
          授权后将签发 60 秒单次消费的交换码，不会在地址栏暴露正式令牌。
        </p>

        <div class="flex gap-2.5 pt-1">
          <UButton
            class="flex-1"
            color="neutral"
            variant="outline"
            label="拒绝"
            :disabled="submitting"
            @click="handleDeny"
          />
          <UButton
            class="flex-1"
            color="primary"
            label="授权 CLI"
            :loading="submitting"
            @click="handleApprove"
          />
        </div>
      </template>
      </div>
    </div>
  </div>
</template>
