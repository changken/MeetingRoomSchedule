import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from './index'
import { useSessionStore } from '../stores/session'

function setup(status: 'anonymous' | 'employee' | 'denied') {
  setActivePinia(createPinia())
  const store = useSessionStore()
  store.status = status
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
