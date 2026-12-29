import {
  applyDocumentThemeColor,
  resolvePwaThemeColor
} from '~/utils/pwaThemeColor'

export default defineNuxtPlugin(() => {
  const colorMode = useColorMode()
  const mediaQuery = window.matchMedia?.('(prefers-color-scheme: dark)') ?? null
  const prefersDark = ref(mediaQuery?.matches ?? false)

  const handleMediaChange = (event: MediaQueryListEvent) => {
    prefersDark.value = event.matches
  }

  if (mediaQuery) {
    if (typeof mediaQuery.addEventListener === 'function') {
      mediaQuery.addEventListener('change', handleMediaChange)
    } else if (typeof mediaQuery.addListener === 'function') {
      mediaQuery.addListener(handleMediaChange)
    }
  }

  const activeThemeColor = computed(() => {
    const mode = colorMode.value && colorMode.value !== 'unknown'
      ? colorMode.value
      : colorMode.preference
    return resolvePwaThemeColor(mode, prefersDark.value)
  })

  useHead({
    meta: [
      {
        name: 'theme-color',
        content: activeThemeColor
      }
    ]
  })

  watch(
    activeThemeColor,
    (color) => {
      applyDocumentThemeColor(document, color)
    },
    { immediate: true }
  )
})
