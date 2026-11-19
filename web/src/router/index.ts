import { createRouter, type RouterHistory } from 'vue-router'
import { useSessionStore, type SessionStatus } from '../stores/session'
import DeniedView from '../views/DeniedView.vue'
import HomeView from '../views/HomeView.vue'
import LoginView from '../views/LoginView.vue'

type RouteName = 'home' | 'denied' | 'login'

// 每種登入狀態只能待在一個畫面：Employee 看主畫面，被拒絕的 Account 看拒絕頁，其餘回登入頁
export function landingFor(status: SessionStatus): RouteName {
  if (status === 'employee') return 'home'
  if (status === 'denied') return 'denied'
  return 'login'
}

export function createAppRouter(history: RouterHistory) {
  const router = createRouter({
    history,
    routes: [
      { path: '/', name: 'home', component: HomeView },
      { path: '/login', name: 'login', component: LoginView },
      { path: '/denied', name: 'denied', component: DeniedView },
    ],
  })

  router.beforeEach(async (to) => {
    const session = useSessionStore()
    if (session.status === 'unknown') {
      await session.init()
    }
    const landing = landingFor(session.status)
    if (to.name !== landing) {
      return { name: landing }
    }
  })

  return router
}
