export function useOnInstanceAdminReady(callback: () => void) {
  const ws = useAtlasWorkspace()

  watch(
    () => [ws.meta.value.loaded, ws.meta.value.me?.isInstanceAdmin] as const,
    ([loaded, isAdmin]) => {
      if (loaded && isAdmin) {
        callback()
      }
    },
    { immediate: true }
  )
}
