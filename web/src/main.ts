import 'bootstrap/dist/css/bootstrap.min.css'
import { createPinia } from 'pinia'
import { createApp } from 'vue'
import { createWebHistory } from 'vue-router'
import App from './App.vue'
import { setUnauthorizedHandler } from './api/client'
import { createAppRouter } from './router'
import { useSessionStore } from './stores/session'

const pinia = createPinia()
const router = createAppRouter(createWebHistory())

// 已登入後任何 API 回 401（token 失效）：清掉登入狀態、回登入頁
// 還沒登入完成（init、登入中）的 401 由 session store 自己處理
setUnauthorizedHandler(() => {
  const session = useSessionStore(pinia)
  if (session.status === 'employee') {
    // signOut 失敗也要回登入頁
    void session.signOut().catch(() => {}).then(() => router.replace({ name: 'login' }))
  }
})

createApp(App).use(pinia).use(router).mount('#app')
