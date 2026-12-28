<script setup lang="ts">
import { authErrorMessage } from '~/utils/signupPolicy'

const api = useAtlasApi()
const toast = useToast()

const form = reactive({
  displayName: '',
  username: '',
  email: ''
})
const initial = reactive({ displayName: '', username: '', email: '' })
const saving = ref(false)
const errorMsg = ref<string | null>(null)

function syncFromSession() {
  const user = api.authClient.snapshot().user
  initial.displayName = user?.displayName ?? ''
  initial.username = user?.username ?? ''
  initial.email = user?.email ?? ''
  form.displayName = initial.displayName
  form.username = initial.username
  form.email = initial.email
}

onMounted(syncFromSession)

const dirty = computed(() =>
  form.displayName.trim() !== initial.displayName
  || form.username.trim() !== initial.username
  || form.email.trim() !== initial.email
)

async function handleSave() {
  errorMsg.value = null
  saving.value = true
  try {
    const email = form.email.trim()
    await api.updateMyProfile({
      displayName: form.displayName.trim() || null,
      username: form.username.trim() || null,
      email: email || null,
      clearEmail: !email && Boolean(initial.email)
    })
    syncFromSession()
    toast.add({ title: '个人资料已更新', color: 'success' })
  } catch (err) {
    errorMsg.value = authErrorMessage(err, '保存个人资料失败')
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <section class="rounded-lg border border-default bg-elevated/30 p-5 space-y-4">
    <div>
      <h2 class="text-sm font-semibold text-default">个人资料</h2>
      <p class="mt-0.5 text-xs text-muted">
        显示名、用户名与邮箱均可自助修改；用户名仅支持小写字母、数字及 . _ -，清空邮箱后将无法使用邮箱登录。
      </p>
    </div>

    <div
      v-if="errorMsg"
      class="rounded-md border border-error/40 bg-error/10 px-3 py-2 text-xs text-error"
      role="alert"
    >
      {{ errorMsg }}
    </div>

    <form class="grid gap-3 sm:grid-cols-2" @submit.prevent="handleSave">
      <UFormField label="显示名">
        <UInput v-model="form.displayName" :ui="{ base: 'text-base sm:text-sm' }" class="w-full" />
      </UFormField>
      <UFormField label="用户名" required>
        <UInput v-model="form.username" autocomplete="username" :ui="{ base: 'text-base sm:text-sm' }" class="w-full" />
      </UFormField>
      <UFormField label="邮箱" class="sm:col-span-2">
        <UInput
          v-model="form.email"
          type="email"
          autocomplete="email"
          placeholder="留空表示不绑定邮箱"
          :ui="{ base: 'text-base sm:text-sm' }"
          class="w-full"
        />
      </UFormField>
      <div class="sm:col-span-2">
        <UButton type="submit" size="sm" color="primary" :loading="saving" :disabled="!dirty" label="保存资料" />
      </div>
    </form>
  </section>
</template>
