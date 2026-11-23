import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useSessionStore } from './session'
import { supabase } from '../lib/supabase'
import { api } from '../api/client'

vi.mock('../lib/supabase', () => ({
  supabase: {
    auth: {
      getSession: vi.fn(),
      signInWithPassword: vi.fn(),
      signOut: vi.fn(),
    },
  },
}))
vi.mock('../api/client', () => ({ api: { GET: vi.fn() } }))

const getSession = vi.mocked(supabase.auth.getSession)
const signInWithPassword = vi.mocked(supabase.auth.signInWithPassword)
const signOut = vi.mocked(supabase.auth.signOut)
const apiGet = vi.mocked(api.GET) as unknown as ReturnType<typeof vi.fn>

const me = { id: 'e1', email: 'alice@changken.net', displayName: 'Alice', role: 'employee' }
const hasSession = () => getSession.mockResolvedValue({ data: { session: { access_token: 't' } }, error: null } as never)
const noSession = () => getSession.mockResolvedValue({ data: { session: null }, error: null } as never)

describe('session store', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.resetAllMocks()
    signOut.mockResolvedValue({ error: null })
  })

  it('沒有 session 時是未登入', async () => {
    noSession()
    const store = useSessionStore()
    await store.init()
    expect(store.status).toBe('anonymous')
    expect(apiGet).not.toHaveBeenCalled()
  })

  it('有 session 且 GET /me 成功時是 Employee，並記下身分', async () => {
    hasSession()
    apiGet.mockResolvedValue({ response: { status: 200 }, data: me })
    const store = useSessionStore()
    await store.init()
    expect(store.status).toBe('employee')
    expect(store.me).toEqual(me)
  })

  it('GET /me 回 403 時是拒絕狀態（有 Account 但不是 Employee）', async () => {
    hasSession()
    apiGet.mockResolvedValue({ response: { status: 403 }, data: undefined })
    const store = useSessionStore()
    await store.init()
    expect(store.status).toBe('denied')
    expect(store.me).toBeNull()
  })

  it('GET /me 回 401 時登出並回到未登入', async () => {
    hasSession()
    apiGet.mockResolvedValue({ response: { status: 401 }, data: undefined })
    const store = useSessionStore()
    await store.init()
    expect(store.status).toBe('anonymous')
    expect(signOut).toHaveBeenCalled()
  })

  it('GET /me 發生其他錯誤時是錯誤狀態，不登出', async () => {
    hasSession()
    apiGet.mockResolvedValue({ response: { status: 500 }, data: undefined })
    const store = useSessionStore()
    await store.init()
    expect(store.status).toBe('error')
    expect(signOut).not.toHaveBeenCalled()
  })

  it('帳密登入成功後取得身分', async () => {
    signInWithPassword.mockResolvedValue({ data: { session: {} }, error: null } as never)
    apiGet.mockResolvedValue({ response: { status: 200 }, data: me })
    const store = useSessionStore()
    await store.signIn('alice@changken.net', 'pw')
    expect(signInWithPassword).toHaveBeenCalledWith({ email: 'alice@changken.net', password: 'pw' })
    expect(store.status).toBe('employee')
  })

  it('帳密錯誤時留在未登入並顯示訊息', async () => {
    signInWithPassword.mockResolvedValue({ data: { session: null }, error: { code: 'invalid_credentials' } } as never)
    const store = useSessionStore()
    await store.signIn('alice@changken.net', 'wrong')
    expect(store.status).toBe('anonymous')
    expect(store.error).toBe('帳號或密碼不正確')
    expect(apiGet).not.toHaveBeenCalled()
  })

  it('登入遇到非帳密問題（例如連線失敗）時，不說成帳密錯誤', async () => {
    signInWithPassword.mockResolvedValue({ data: { session: null }, error: { message: 'fetch failed' } } as never)
    const store = useSessionStore()
    await store.signIn('alice@changken.net', 'pw')
    expect(store.error).toBe('登入失敗，請稍後再試')
  })

  it('登出後清掉身分並回到未登入', async () => {
    hasSession()
    apiGet.mockResolvedValue({ response: { status: 200 }, data: me })
    const store = useSessionStore()
    await store.init()
    await store.signOut()
    expect(signOut).toHaveBeenCalled()
    expect(store.status).toBe('anonymous')
    expect(store.me).toBeNull()
  })

  it('登出呼叫失敗時，本機仍清掉身分並回到未登入', async () => {
    hasSession()
    apiGet.mockResolvedValue({ response: { status: 200 }, data: me })
    const store = useSessionStore()
    await store.init()
    signOut.mockRejectedValue(new Error('network'))
    await expect(store.signOut()).rejects.toThrow()
    expect(store.status).toBe('anonymous')
    expect(store.me).toBeNull()
  })
})
