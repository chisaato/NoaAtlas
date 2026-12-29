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
        { name: 'theme-color', content: '#111520' },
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
      ],
      script: [
        {
          // 首屏挂载前同步 theme-color，避免系统配色与 nuxt-color-mode 偏好不一致时闪现白条
          innerHTML: "(()=>{try{const s=localStorage.getItem('nuxt-color-mode')||'system';const d=s==='dark'||(s!=='light'&&window.matchMedia('(prefers-color-scheme: dark)').matches);const c=d?'#111520':'#f8fafc';const ms=document.head.querySelectorAll('meta[name=\"theme-color\"]');let m=ms[0];if(!m){m=document.createElement('meta');m.setAttribute('name','theme-color');document.head.appendChild(m);}m.removeAttribute('media');m.setAttribute('content',c);for(let i=1;i<ms.length;i++)ms[i].remove();}catch{}})();"
        }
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
