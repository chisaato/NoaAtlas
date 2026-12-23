export default defineAppConfig({
  ui: {
    colors: {
      primary: 'indigo',
      neutral: 'zinc'
    },
    // Nuxt UI v4 默认 badge xs/sm 仅 8px/10px，中文界面难以辨认；统一抬升到清晰可读的 11px/12px
    badge: {
      variants: {
        size: {
          xs: {
            base: 'text-[11px]/4 px-1.5 py-0.5 gap-1 rounded'
          },
          sm: {
            base: 'text-xs/4 px-2 py-0.5 gap-1 rounded'
          },
          md: {
            base: 'text-xs/4 px-2.5 py-1 gap-1.5 rounded-md'
          }
        }
      }
    }
  }
})
