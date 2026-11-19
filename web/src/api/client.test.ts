import { afterEach, describe, expect, it, vi } from 'vitest'

vi.mock('../lib/supabase', () => ({
  supabase: { auth: { getSession: async () => ({ data: { session: null } }) } },
}))

describe('API client', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
    vi.resetModules()
  })

  it('任何 API 回 401 都會通知已註冊的處理函式', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('{}', { status: 401 })))
    const { api, setUnauthorizedHandler } = await import('./client')
    const handler = vi.fn()
    setUnauthorizedHandler(handler)

    await api.GET('/rooms')

    expect(handler).toHaveBeenCalledTimes(1)
  })

  it('回 200 時不會通知', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => Response.json([])))
    const { api, setUnauthorizedHandler } = await import('./client')
    const handler = vi.fn()
    setUnauthorizedHandler(handler)

    await api.GET('/rooms')

    expect(handler).not.toHaveBeenCalled()
  })
})
