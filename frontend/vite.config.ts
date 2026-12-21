import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
import ui from '@nuxt/ui/vite'

export default defineConfig({
  plugins: [
    vue(),
    ui({
      ui: {
        colors: {
          primary: 'indigo',
          neutral: 'zinc'
        }
      }
    })
  ],
  server: {
    port: 5173,
    proxy: {
      // 开发期将所有 /api 请求代理到本地 Orchard Core (ocmvc) 后端
      '/api': {
        target: 'http://127.0.0.1:5100',
        changeOrigin: true
      }
    }
  }
})
