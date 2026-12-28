export const SEARCH_DEBOUNCE_MS = 180

export interface DebouncedController {
  schedule: (fn: () => void) => void
  cancel: () => void
  flush: () => void
}

/**
 * 轻量可单测防抖控制器：支持 schedule / cancel / flush，便于在组件关闭或卸载时清理 timer 防内存泄漏。
 */
export function createDebouncedController(delayMs = SEARCH_DEBOUNCE_MS): DebouncedController {
  let timer: ReturnType<typeof setTimeout> | null = null
  let pendingFn: (() => void) | null = null

  function cancel() {
    if (timer !== null) {
      clearTimeout(timer)
      timer = null
    }
    pendingFn = null
  }

  function schedule(fn: () => void) {
    if (timer !== null) {
      clearTimeout(timer)
    }
    pendingFn = fn
    timer = setTimeout(() => {
      const run = pendingFn
      timer = null
      pendingFn = null
      run?.()
    }, delayMs)
  }

  function flush() {
    if (timer !== null) {
      clearTimeout(timer)
      timer = null
    }
    const run = pendingFn
    pendingFn = null
    run?.()
  }

  return { schedule, cancel, flush }
}
