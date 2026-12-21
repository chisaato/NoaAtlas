import './assets/css/main.css'
import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import ui from '@nuxt/ui/vue-plugin'
import App from './App.vue'
import IssuesView from './views/IssuesView.vue'

const router = createRouter({
  history: createWebHistory(),
  routes: [
    { path: '/', name: 'issues', component: IssuesView },
    { path: '/projects/:key', name: 'project-issues', component: IssuesView }
  ]
})

const app = createApp(App)
app.use(router)
app.use(ui)
app.mount('#app')
