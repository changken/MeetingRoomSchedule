import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

const get = vi.fn()
vi.mock('../api/client', () => ({ api: { GET: (...args: unknown[]) => get(...args) } }))

import { useRulesStore } from './rules'

const body = {
  slotMinutes: 30,
  minDurationMinutes: 30,
  maxDurationMinutes: 240,
  bookingHorizonDays: 30,
  openingTime: '09:00',
  closingTime: '18:00',
  timeZone: 'Asia/Taipei',
  openDays: [1, 2, 3, 4, 5],
  checkInOpensBeforeMinutes: 10,
  checkInDeadlineMinutes: 15,
}

const ok = () => Promise.resolve({ data: body, response: { ok: true, status: 200 } })

describe('規則參數載入', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    get.mockReset()
  })

  it('兩個畫面同時載入只打一次 API', async () => {
    get.mockImplementation(ok)
    const store = useRulesStore()
    await Promise.all([store.load(), store.load()])
    expect(get).toHaveBeenCalledTimes(1)
  })

  it('載入失敗後可以重試', async () => {
    get.mockImplementationOnce(() => Promise.resolve({ error: { detail: '壞了' }, response: { ok: false, status: 500 } }))
    const store = useRulesStore()
    await expect(store.load()).rejects.toThrow('壞了')
    get.mockImplementation(ok)
    await expect(store.load()).resolves.toBeTruthy()
    expect(get).toHaveBeenCalledTimes(2)
  })

  it('同時載入失敗時各自收到錯誤，且之後可以重試', async () => {
    get.mockImplementationOnce(() => Promise.resolve({ error: { detail: '壞了' }, response: { ok: false, status: 500 } }))
    const store = useRulesStore()
    const results = await Promise.allSettled([store.load(), store.load()])
    expect(results.map((r) => r.status)).toEqual(['rejected', 'rejected'])
    expect(get).toHaveBeenCalledTimes(1)
    get.mockImplementation(ok)
    await expect(store.load()).resolves.toBeTruthy()
  })
})
