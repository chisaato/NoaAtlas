interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<void>
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed'; platform: string }>
}

const isOnline = ref(true)
const needRefresh = ref(false)
const canInstall = ref(false)
const isStandalone = ref(false)
const updateDismissed = ref(false)

let deferredInstallPrompt: BeforeInstallPromptEvent | null = null
let waitingWorker: ServiceWorker | null = null
let userRequestedUpdate = false
let isInitialized = false

export function detectStandalone(): boolean {
  if (typeof window === 'undefined') return false
  const nav = window.navigator as Navigator & { standalone?: boolean }
  return (
    window.matchMedia('(display-mode: standalone)').matches ||
    window.matchMedia('(display-mode: window-controls-overlay)').matches ||
    nav.standalone === true
  )
}

export function initPwaRuntime() {
  if (typeof window === 'undefined' || isInitialized) return
  isInitialized = true

  isOnline.value = navigator.onLine
  isStandalone.value = detectStandalone()

  window.addEventListener('online', () => {
    isOnline.value = true
  })

  window.addEventListener('offline', () => {
    isOnline.value = false
  })

  window.addEventListener('beforeinstallprompt', (event) => {
    event.preventDefault()
    deferredInstallPrompt = event as BeforeInstallPromptEvent
    canInstall.value = true
  })

  window.addEventListener('appinstalled', () => {
    deferredInstallPrompt = null
    canInstall.value = false
    isStandalone.value = true
  })

  if (!('serviceWorker' in navigator)) return

  // 仅在安全上下文（HTTPS 或 localhost）下注册 Service Worker
  if (!window.isSecureContext) return

  if (isStandalone.value && navigator.storage?.persist) {
    void navigator.storage.persist().catch(() => undefined)
  }

  // 开发模式下不注册 SW，避免干扰 Vite HMR 与热更新；可通过构建预览或生产环境自动启用
  if (import.meta.dev) return

  const hadController = Boolean(navigator.serviceWorker.controller)
  let refreshing = false
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (!hadController && !userRequestedUpdate) return
    if (refreshing) return
    refreshing = true
    window.location.reload()
  })

  window.addEventListener('load', () => {
    navigator.serviceWorker
      .register('/sw.js', { scope: '/' })
      .then((registration) => {
        if (registration.waiting) {
          waitingWorker = registration.waiting
          needRefresh.value = true
        }

        registration.addEventListener('updatefound', () => {
          const installing = registration.installing
          if (!installing) return
          installing.addEventListener('statechange', () => {
            if (installing.state === 'installed' && navigator.serviceWorker.controller) {
              waitingWorker = registration.waiting ?? installing
              updateDismissed.value = false
              needRefresh.value = true
            }
          })
        })

        // 切回前台时顺带检查一次新版本
        document.addEventListener('visibilitychange', () => {
          if (document.visibilityState === 'visible') {
            registration.update().catch(() => undefined)
          }
        })
      })
      .catch(() => {
        // SW 注册失败不影响主业务正常使用
      })
  })
}

export function usePwa() {
  async function applyUpdate() {
    userRequestedUpdate = true
    if (waitingWorker) {
      waitingWorker.postMessage({ type: 'SKIP_WAITING' })
      return
    }
    if (typeof window !== 'undefined') {
      window.location.reload()
    }
  }

  function dismissUpdate() {
    updateDismissed.value = true
  }

  async function promptInstall(): Promise<boolean> {
    if (!deferredInstallPrompt) return false
    await deferredInstallPrompt.prompt()
    const choice = await deferredInstallPrompt.userChoice
    deferredInstallPrompt = null
    canInstall.value = false
    return choice.outcome === 'accepted'
  }

  return {
    isOnline: readonly(isOnline),
    needRefresh: computed(() => needRefresh.value && !updateDismissed.value),
    canInstall: readonly(canInstall),
    isStandalone: readonly(isStandalone),
    applyUpdate,
    dismissUpdate,
    promptInstall,
  }
}
