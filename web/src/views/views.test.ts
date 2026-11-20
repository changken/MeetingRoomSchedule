import { beforeEach, describe, expect, it, vi } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import LoginView from './LoginView.vue'
import DeniedView from './DeniedView.vue'
import AppLayout from '../components/AppLayout.vue'
import { demoAccounts } from '../demo/accounts'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn() } }))

async function mountView(component: object, status: 'anonymous' | 'employee' | 'denied') {
  const pinia = createPinia()
  setActivePinia(pinia)
  const store = useSessionStore()
  store.status = status
  const router = createAppRouter(createMemoryHistory())
  await router.push(status === 'employee' ? '/' : status === 'denied' ? '/denied' : '/login')
  await router.isReady()
  const wrapper = mount(component, { global: { plugins: [pinia, router] } })
  return { wrapper, store, router }
}

describe('登入頁', () => {
  beforeEach(() => vi.restoreAllMocks())

  it('每個 demo 帳號都有一鍵登入按鈕，各自的密碼直接顯示在頁面上', async () => {
    const { wrapper } = await mountView(LoginView, 'anonymous')
    for (const account of demoAccounts) {
      expect(account.password).not.toBe('')
      expect(wrapper.text()).toContain(account.label)
      expect(wrapper.text()).toContain(account.password)
    }
    expect(wrapper.text()).toContain('示範用')
  })

  it('按 demo 按鈕會用該帳號和公開密碼登入，登入成功後進主畫面', async () => {
    const { wrapper, store, router } = await mountView(LoginView, 'anonymous')
    vi.spyOn(store, 'signIn').mockImplementation(async () => {
      store.status = 'employee'
    })
    await wrapper.find('[data-testid="demo-login"]').trigger('click')
    await flushPromises()
    expect(store.signIn).toHaveBeenCalledWith(demoAccounts[0].email, demoAccounts[0].password)
    expect(router.currentRoute.value.name).toBe('room-search')
  })

  it('帳密表單送出會呼叫登入', async () => {
    const { wrapper, store } = await mountView(LoginView, 'anonymous')
    const signIn = vi.spyOn(store, 'signIn').mockResolvedValue()
    await wrapper.find('input[type="email"]').setValue('a@b.c')
    await wrapper.find('input[type="password"]').setValue('secret')
    await wrapper.find('form').trigger('submit')
    expect(signIn).toHaveBeenCalledWith('a@b.c', 'secret')
  })

  it('登入失敗時顯示錯誤訊息', async () => {
    const { wrapper, store } = await mountView(LoginView, 'anonymous')
    store.error = '帳號或密碼不正確'
    await wrapper.vm.$nextTick()
    expect(wrapper.text()).toContain('帳號或密碼不正確')
  })
})

describe('拒絕頁', () => {
  it('說明你不是員工，並提供 demo 帳號按鈕', async () => {
    const { wrapper } = await mountView(DeniedView, 'denied')
    expect(wrapper.text()).toContain('你不是員工')
    expect(wrapper.findAll('[data-testid="demo-login"]').length).toBe(demoAccounts.length)
  })

  it('可以登出，登出後回到登入頁', async () => {
    const { wrapper, store, router } = await mountView(DeniedView, 'denied')
    vi.spyOn(store, 'signOut').mockImplementation(async () => {
      store.status = 'anonymous'
    })
    await wrapper.find('[data-testid="sign-out"]').trigger('click')
    await flushPromises()
    expect(store.signOut).toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe('login')
  })
})

describe('主畫面外框', () => {
  it('顯示顯示名稱和角色', async () => {
    const { wrapper, store } = await mountView(AppLayout, 'employee')
    store.me = { id: 'e1', email: 'dave@changken.net', displayName: 'Dave', role: 'admin' }
    await wrapper.vm.$nextTick()
    expect(wrapper.text()).toContain('Dave')
    expect(wrapper.text()).toContain('管理員')
  })

  it('登出後回到登入頁', async () => {
    const { wrapper, store, router } = await mountView(AppLayout, 'employee')
    store.me = { id: 'e1', email: 'alice@changken.net', displayName: 'Alice', role: 'employee' }
    await wrapper.vm.$nextTick()
    vi.spyOn(store, 'signOut').mockImplementation(async () => {
      store.status = 'anonymous'
      store.me = null
    })
    await wrapper.find('[data-testid="sign-out"]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.name).toBe('login')
  })
})
