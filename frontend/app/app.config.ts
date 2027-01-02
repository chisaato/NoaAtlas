export default defineAppConfig({
  ui: {
    colors: {
      primary: 'blue',
      neutral: 'slate'
    },
    // Nuxt UI v4 默认 badge xs/sm 仅 8px/10px、select label 仅 10px，中文界面难以辨认；统一抬升至 >= 12px (text-xs)
    badge: {
      variants: {
        size: {
          xs: {
            base: 'text-xs/4 px-2 py-0.5 gap-1 rounded'
          },
          sm: {
            base: 'text-xs/5 px-2.5 py-1 gap-1.5 rounded-md'
          },
          md: {
            base: 'text-sm/5 px-3 py-1 gap-1.5 rounded-md'
          }
        }
      }
    },
    select: {
      variants: {
        size: {
          xs: {
            label: 'p-1 text-xs/4 gap-1'
          },
          sm: {
            label: 'p-1.5 text-xs/4 gap-1.5'
          }
        }
      }
    },
    selectMenu: {
      variants: {
        size: {
          xs: {
            label: 'p-1 text-xs/4 gap-1'
          },
          sm: {
            label: 'p-1.5 text-xs/4 gap-1.5'
          }
        }
      }
    },
    // 移除 @nuxt/ui 默认在 editor.slots.base 上注入的 sm:px-8，避免正文与标题/源码视图之间产生 32px 水平错位
    editor: {
      slots: {
        base: 'px-0 sm:px-0'
      }
    }
  }
})
