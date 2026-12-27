import { writePrecacheManifest } from './scripts/precacheManifest.mjs'

// 允许通过环境变量放行本地 HTTPS 反向代理域名，避免 Vite 拦截非 localhost Host 头
const devAllowedHosts = (
  (globalThis as { process?: { env?: Record<string, string | undefined> } }).process?.env
    ?.NUXT_DEV_ALLOWED_HOSTS ?? ''
)
  .split(',')
  .map((host: string) => host.trim())
  .filter(Boolean)

export default defineNuxtConfig({
  compatibilityDate: '2025-07-15',
  // 登录态基于 Bearer Token + localStorage，关闭 SSR 避免未登录首屏先闪空工作台再跳转登录页
  ssr: false,
  devtools: { enabled: false },
  modules: ['@nuxt/ui'],
  css: ['~/assets/css/main.css'],

  app: {
    head: {
      title: 'Noa.Atlas',
      htmlAttrs: {
        lang: 'zh-CN'
      },
      meta: [
        { name: 'viewport', content: 'width=device-width, initial-scale=1, viewport-fit=cover' },
        { name: 'color-scheme', content: 'light dark' },
        { name: 'description', content: '个人与小团队项目任务管理与速记工作台' },
        { name: 'theme-color', content: '#f8fafc', media: '(prefers-color-scheme: light)' },
        { name: 'theme-color', content: '#0b1120', media: '(prefers-color-scheme: dark)' },
        { name: 'apple-mobile-web-app-capable', content: 'yes' },
        { name: 'apple-mobile-web-app-status-bar-style', content: 'black-translucent' },
        { name: 'apple-mobile-web-app-title', content: 'Noa.Atlas' },
        { name: 'mobile-web-app-capable', content: 'yes' },
        { name: 'format-detection', content: 'telephone=no' }
      ],
      link: [
        { rel: 'manifest', href: '/manifest.webmanifest' },
        { rel: 'icon', type: 'image/svg+xml', href: '/icon.svg' },
        { rel: 'icon', type: 'image/x-icon', href: '/favicon.ico', sizes: 'any' },
        { rel: 'apple-touch-icon', href: '/apple-touch-icon.png', sizes: '180x180' }
      ]
    }
  },

  vite: {
    server: {
      allowedHosts: devAllowedHosts.length > 0 ? devAllowedHosts : undefined
    }
  },

  hooks: {
    'nitro:build:public-assets'(nitro) {
      writePrecacheManifest(nitro.options.output.publicDir)
    }
  },

  runtimeConfig: {
    apiTarget: 'http://127.0.0.1:17480',
    public: {
      apiBaseUrl: ''
    }
  }
})
