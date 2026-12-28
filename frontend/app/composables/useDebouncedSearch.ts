import { createDebouncedController, SEARCH_DEBOUNCE_MS } from '~/utils/debounce'

/**
 * 可复用的防抖搜索状态管理：统一处理输入防抖、立即清空以及组件卸载时取消未触发 timer。
 */
export function useDebouncedSearch(delayMs = SEARCH_DEBOUNCE_MS) {
  const searchInput = ref('')
  const debouncedSearch = ref('')
  const debouncer = createDebouncedController(delayMs)

  function clearSearch() {
    debouncer.cancel()
    searchInput.value = ''
    debouncedSearch.value = ''
  }

  watch(searchInput, (val) => {
    if (!val.trim()) {
      debouncer.cancel()
      debouncedSearch.value = ''
      return
    }
    debouncer.schedule(() => {
      debouncedSearch.value = val
    })
  })

  onBeforeUnmount(() => {
    debouncer.cancel()
  })

  return {
    searchInput,
    debouncedSearch,
    clearSearch
  }
}
