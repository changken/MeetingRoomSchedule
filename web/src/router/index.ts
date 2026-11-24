import { createRouter, type RouterHistory } from 'vue-router'
import { useSessionStore, type SessionStatus } from '../stores/session'
import AdminEquipmentView from '../views/AdminEquipmentView.vue'
import AdminRoomsView from '../views/AdminRoomsView.vue'
import BookingNewView from '../views/BookingNewView.vue'
import DeniedView from '../views/DeniedView.vue'
import LoginView from '../views/LoginView.vue'
import MyBookingsView from '../views/MyBookingsView.vue'
import RoomScheduleView from '../views/RoomScheduleView.vue'
import RoomSearchView from '../views/RoomSearchView.vue'

type RouteName = 'room-search' | 'denied' | 'login'
// admin 是 employee 的子集：只有 role 是 admin 的 Employee 能進
type Access = 'employee' | 'admin' | 'denied' | 'anonymous'

// 每種登入狀態只能看自己那一類畫面：Employee 看主畫面們，被拒絕的 Account 看拒絕頁，其餘回登入頁
export function landingFor(status: SessionStatus): RouteName {
  if (status === 'employee') return 'room-search'
  if (status === 'denied') return 'denied'
  return 'login'
}

function accessFor(status: SessionStatus): Access {
  if (status === 'employee') return 'employee'
  if (status === 'denied') return 'denied'
  return 'anonymous'
}

export function createAppRouter(history: RouterHistory) {
  const router = createRouter({
    history,
    routes: [
      { path: '/', name: 'room-search', component: RoomSearchView, meta: { access: 'employee' } },
      { path: '/rooms/:id/schedule', name: 'room-schedule', component: RoomScheduleView, meta: { access: 'employee' } },
      { path: '/bookings/new', name: 'booking-new', component: BookingNewView, meta: { access: 'employee' } },
      { path: '/bookings/mine', name: 'my-bookings', component: MyBookingsView, meta: { access: 'employee' } },
      { path: '/admin/rooms', name: 'admin-rooms', component: AdminRoomsView, meta: { access: 'admin' } },
      { path: '/admin/equipment', name: 'admin-equipment', component: AdminEquipmentView, meta: { access: 'admin' } },
      { path: '/login', name: 'login', component: LoginView, meta: { access: 'anonymous' } },
      { path: '/denied', name: 'denied', component: DeniedView, meta: { access: 'denied' } },
      // 不存在的網址：導回各登入狀態的落地頁
      {
        path: '/:pathMatch(.*)*',
        name: 'not-found',
        redirect: () => ({ name: landingFor(useSessionStore().status) }),
      },
    ],
  })

  router.beforeEach(async (to) => {
    const session = useSessionStore()
    if (session.status === 'unknown') {
      await session.init()
    }
    const actual = accessFor(session.status)
    const allowed = to.meta.access === 'admin' ? actual === 'employee' && session.me?.role === 'admin' : to.meta.access === actual
    if (!allowed) {
      return { name: landingFor(session.status) }
    }
  })

  return router
}
