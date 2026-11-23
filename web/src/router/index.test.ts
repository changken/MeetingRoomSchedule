import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from './index'
import { useSessionStore } from '../stores/session'

function setup(status: 'anonymous' | 'employee' | 'denied', role = 'employee') {
  setActivePinia(createPinia())
  const store = useSessionStore()
  store.status = status
  if (status === 'employee') store.me = { id: 'e1', email: 'a@b.c', displayName: 'A', role }
  return createAppRouter(createMemoryHistory())
}

describe('路由守衛', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('未登入進主畫面會被導到登入頁', async () => {
    const router = setup('anonymous')
    await router.push('/')
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('Employee 進登入頁會被導回主畫面', async () => {
    const router = setup('employee')
    await router.push('/login')
    expect(router.currentRoute.value.name).toBe('room-search')
  })

  it('不是 Employee 的 Account 進主畫面會看到拒絕頁', async () => {
    const router = setup('denied')
    await router.push('/')
    expect(router.currentRoute.value.name).toBe('denied')
  })

  it('不是被拒絕的人直接開拒絕頁會被導走', async () => {
    const router = setup('anonymous')
    await router.push('/denied')
    expect(router.currentRoute.value.name).toBe('login')
  })
})

describe('不存在的網址', () => {
  it('未登入會被導到登入頁', async () => {
    const router = setup('anonymous')
    await router.push('/no/such/page')
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('Employee 會被導回主畫面', async () => {
    const router = setup('employee')
    await router.push('/no/such/page')
    expect(router.currentRoute.value.name).toBe('room-search')
  })

  it('被拒絕的 Account 會被導到拒絕頁', async () => {
    const router = setup('denied')
    await router.push('/no/such/page')
    expect(router.currentRoute.value.name).toBe('denied')
  })
})

describe('管理員維護頁', () => {
  it('一般員工直接輸入維護頁網址會被導回主畫面', async () => {
    const router = setup('employee')
    await router.push('/admin/rooms')
    expect(router.currentRoute.value.name).toBe('room-search')
    await router.push('/admin/equipment')
    expect(router.currentRoute.value.name).toBe('room-search')
  })

  it('管理員可以進會議室和設備維護頁', async () => {
    const router = setup('employee', 'admin')
    await router.push('/admin/rooms')
    expect(router.currentRoute.value.name).toBe('admin-rooms')
    await router.push('/admin/equipment')
    expect(router.currentRoute.value.name).toBe('admin-equipment')
  })

  it('未登入進維護頁會被導到登入頁', async () => {
    const router = setup('anonymous')
    await router.push('/admin/rooms')
    expect(router.currentRoute.value.name).toBe('login')
  })
})
