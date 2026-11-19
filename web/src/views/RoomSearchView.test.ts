import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import RoomSearchView from './RoomSearchView.vue'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn() }, setUnauthorizedHandler: vi.fn() }))

const get = api.GET as unknown as ReturnType<typeof vi.fn>

const rules = {
  slotMinutes: 15,
  minDurationMinutes: 15,
  maxDurationMinutes: 240,
  bookingHorizonDays: 30,
  openingTime: '08:00',
  closingTime: '20:00',
  timeZone: 'Asia/Taipei',
  openDays: [1, 2, 3, 4, 5],
  checkInOpensBeforeMinutes: 10,
  checkInDeadlineMinutes: 15,
}
const projector = { code: 'projector', name: '投影機' }
const rooms = [
  { id: 'r1', name: '大會議室', capacity: 12, isActive: true, equipment: [projector] },
  { id: 'r2', name: '舊會議室', capacity: 4, isActive: false, equipment: [] },
]

function ok(data: unknown) {
  return { data, response: { status: 200 } }
}

function respond(overrides: Record<string, unknown> = {}) {
  const responses: Record<string, unknown> = {
    '/booking-rules': ok(rules),
    '/equipment': ok([{ id: 'e1', ...projector }]),
    '/rooms': ok(rooms),
    ...overrides,
  }
  get.mockImplementation(async (path: string) => responses[path])
}

async function mountPage(search = '') {
  const pinia = createPinia()
  setActivePinia(pinia)
  useSessionStore().status = 'employee'
  const router = createAppRouter(createMemoryHistory())
  await router.push(`/${search}`)
  await router.isReady()
  const wrapper = mount(RoomSearchView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return wrapper
}

async function fillPeriod(wrapper: Awaited<ReturnType<typeof mountPage>>, date: string) {
  await wrapper.find('[data-testid="period-date"]').setValue(date)
  await wrapper.find('[data-testid="period-start"]').setValue('09:00')
  await wrapper.find('[data-testid="period-end"]').setValue('10:00')
}

describe('找會議室', () => {
  beforeEach(() => {
    get.mockReset()
    // 固定「現在」在測試用的日期之前，避免日期過去後測試失效
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-11-19T00:00:00Z') })
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('一進來就列出全部會議室的名稱、容量和設備，停用的有標示', async () => {
    respond()
    const wrapper = await mountPage()
    const text = wrapper.find('[data-testid="room-list"]').text()
    expect(text).toContain('大會議室')
    expect(text).toContain('容量 12 人')
    expect(text).toContain('投影機')
    expect(text).toContain('已停用')
  })

  it('開始時間的下拉選單只有對齊時間格的選項，結束時間依開始時間限制', async () => {
    respond()
    const wrapper = await mountPage()
    const starts = wrapper.findAll('[data-testid="period-start"] option').map((o) => o.text())
    expect(starts).toContain('08:00')
    expect(starts).toContain('08:15')
    expect(starts).not.toContain('08:10')
    await wrapper.find('[data-testid="period-start"]').setValue('09:00')
    const ends = wrapper.findAll('[data-testid="period-end"] option').map((o) => o.text())
    expect(ends).toContain('09:15')
    expect(ends).toContain('13:00')
    expect(ends).not.toContain('13:15')
    expect(wrapper.text()).toContain('台北時間')
  })

  it('選到週末會看到不開放的提示，而且不能搜尋', async () => {
    respond()
    const wrapper = await mountPage()
    await fillPeriod(wrapper, '2026-11-21')
    expect(wrapper.find('[data-testid="closed-day-hint"]').exists()).toBe(true)
    expect(wrapper.find('[data-testid="search"]').attributes('disabled')).toBeDefined()
  })

  it('搜尋會把台北時間換算成 UTC 送出，結果照後端回的順序顯示', async () => {
    const available = [
      { id: 'r2', name: '小會議室', capacity: 4, equipments: [] },
      { id: 'r1', name: '大會議室', capacity: 12, equipments: [projector] },
    ]
    respond({ '/rooms/available': ok(available) })
    const wrapper = await mountPage()
    await fillPeriod(wrapper, '2026-11-20')
    await wrapper.find('[data-testid="attendees"]').setValue('3')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(get).toHaveBeenCalledWith('/rooms/available', {
      params: {
        query: {
          start: '2026-11-20T01:00:00.000Z',
          end: '2026-11-20T02:00:00.000Z',
          attendees: 3,
          equipment: [],
        },
      },
    })
    const names = wrapper.findAll('[data-testid="room-list"] strong').map((s) => s.text())
    expect(names).toEqual(['小會議室', '大會議室'])
  })

  it('從找空房結果按預約，會帶著會議室和已選的時段進預約表單；停用的會議室沒有預約按鈕', async () => {
    respond({ '/rooms/available': ok([{ id: 'r1', name: '大會議室', capacity: 12, equipments: [] }]) })
    const wrapper = await mountPage()
    expect(wrapper.findAll('[data-testid="book"]')).toHaveLength(1) // 停用的舊會議室沒有
    await fillPeriod(wrapper, '2026-11-20')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    const href = wrapper.find('[data-testid="book"]').attributes('href')
    expect(href).toBe('/bookings/new?roomId=r1&date=2026-11-20&start=09:00&end=10:00&attendees=1')
  })

  it('網址帶著完整條件時，進頁面就還原條件並直接搜尋', async () => {
    respond({ '/rooms/available': ok([{ id: 'r1', name: '大會議室', capacity: 12, equipments: [] }]) })
    const wrapper = await mountPage('?date=2026-11-20&start=09:00&end=10:00&attendees=5&equipment=projector')

    expect(get).toHaveBeenCalledWith('/rooms/available', {
      params: {
        query: {
          start: '2026-11-20T01:00:00.000Z',
          end: '2026-11-20T02:00:00.000Z',
          attendees: 5,
          equipment: ['projector'],
        },
      },
    })
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('09:00')
    expect((wrapper.find('[data-testid="attendees"]').element as HTMLInputElement).value).toBe('5')
    expect(wrapper.find('[data-testid="room-list"]').text()).toContain('大會議室')
  })

  it('網址上壞掉的值會被忽略，用預設值，不會送出搜尋', async () => {
    respond()
    const wrapper = await mountPage('?date=%3Cscript%3E&start=09:07&end=zzz&attendees=-5&equipment=hacker')

    expect(get).not.toHaveBeenCalledWith('/rooms/available', expect.anything())
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('')
    expect((wrapper.find('[data-testid="attendees"]').element as HTMLInputElement).value).toBe('1')
    expect(wrapper.find('[data-testid="room-list"]').text()).toContain('大會議室')
  })

  it('搜尋後條件會寫進網址', async () => {
    respond({ '/rooms/available': ok([]) })
    const pinia = createPinia()
    setActivePinia(pinia)
    useSessionStore().status = 'employee'
    const router = createAppRouter(createMemoryHistory())
    await router.push('/')
    await router.isReady()
    const wrapper = mount(RoomSearchView, { global: { plugins: [pinia, router] } })
    await flushPromises()
    await fillPeriod(wrapper, '2026-11-20')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(router.currentRoute.value.query).toMatchObject({
      date: '2026-11-20',
      start: '09:00',
      end: '10:00',
      attendees: '1',
    })
  })

  it('這個時段沒有可用的會議室時，顯示沒有結果的畫面', async () => {
    respond({ '/rooms/available': ok([]) })
    const wrapper = await mountPage()
    await fillPeriod(wrapper, '2026-11-20')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('[data-testid="empty"]').text()).toContain('沒有符合條件')
  })

  it('找空房被後端擋下時，直接顯示後端的 detail', async () => {
    respond({
      '/rooms/available': { error: { detail: '開始時間必須晚於現在' }, response: { status: 400 } },
    })
    const wrapper = await mountPage()
    await fillPeriod(wrapper, '2026-11-20')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('開始時間必須晚於現在')
  })

  it('網路失敗時顯示明確的訊息，按重試後恢復', async () => {
    get.mockRejectedValue(new TypeError('Failed to fetch'))
    const wrapper = await mountPage()
    expect(wrapper.text()).toContain('無法連線到伺服器')

    respond()
    await wrapper.find('[data-testid="retry"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="room-list"]').text()).toContain('大會議室')
  })
})
