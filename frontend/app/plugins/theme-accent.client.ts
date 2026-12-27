export default defineNuxtPlugin(() => {
  const { initThemeAccent } = useThemeAccent()
  initThemeAccent()
})
