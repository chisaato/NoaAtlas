export default defineNuxtConfig({
  compatibilityDate: '2025-07-15',
  devtools: { enabled: false },
  modules: ['@nuxt/ui'],
  css: ['~/assets/css/main.css'],

  app: {
    head: {
      title: 'Noa.Atlas'
    }
  },

  runtimeConfig: {
    apiTarget: 'http://127.0.0.1:5000',
    public: {
      apiBaseUrl: ''
    }
  }
})
