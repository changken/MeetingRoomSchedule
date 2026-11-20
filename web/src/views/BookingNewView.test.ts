import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import BookingNewView from './BookingNewView.vue'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn(), POST: vi.fn() }, setUnauthorizedHandler: vi.fn() }))

const get = api.GET as unknown as ReturnType<typeof vi.fn>
const post = api.POST as unknown as ReturnType<typeof vi.fn>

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
const rooms = [
  { id: 'r1', name: '大會議室', capacity: 12, isActive: true, equipment: [] },
  { id: 'r2', name: '舊會議室', capacity: 4, isActive: false, equipment: [] },
]

const createdBooking = {
  id: 'b1',
  room: { id: 'r1', name: '大會議室' },
  organizer: { id: 'e1', displayName: 'Alice' },
  subject: '週會',
  expectedAttendees: 4,
  start: '2026-11-20T01:00:00Z',
  end: '2026-11-20T02:00:00Z',
  status: 'confirmed',
}

async function mountPage(search = '?roomId=r1&date=2026-11-20&start=09:00&end=10:00&attendees=4') {
  const pinia = createPinia()
  setActivePinia(pinia)
  useSessionStore().status = 'employee'
  const router = createAppRouter(createMemoryHistory())
  await router.push(`/bookings/new${search}`)
  await router.isReady()
  const wrapper = mount(BookingNewView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return wrapper
}

const keyOf = (call: number) => post.mock.calls[call][1].params.header['Idempotency-Key']

describe('建立預約', () => {
  beforeEach(() => {
    get.mockReset()
    post.mockReset()
    vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-11-19T00:00:00Z') })
    get.mockImplementation(async (path: string) =>
      path === '/booking-rules' ? { data: rules } : { data: rooms },
    )
  })

  afterEach(() => vi.useRealTimers())

  it('從找空房帶入會議室和時段，只列出啟用中的會議室', async () => {
    const wrapper = await mountPage()
    const options = wrapper.findAll('[data-testid="room"] option').map((o) => o.text())
    expect(options.join()).toContain('大會議室')
    expect(options.join()).not.toContain('舊會議室')
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('09:00')
    expect((wrapper.find('[data-testid="room"]').element as HTMLSelectElement).value).toBe('r1')
    expect((wrapper.find('[data-testid="period-end"]').element as HTMLSelectElement).value).toBe('10:00')
    expect((wrapper.find('[data-testid="attendees"]').element as HTMLInputElement).value).toBe('4')
    expect((wrapper.find('[data-testid="period-date"]').element as HTMLInputElement).value).toBe('2026-11-20')
  })

  it('網址帶來壞掉的值或不存在的會議室時，忽略它們，不帶入表單', async () => {
    const wrapper = await mountPage('?roomId=hacker&date=abc&start=09:07&end=10:00&attendees=-2')
    expect((wrapper.find('[data-testid="room"]').element as HTMLSelectElement).value).toBe('')
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('')
    expect((wrapper.find('[data-testid="attendees"]').element as HTMLInputElement).value).toBe('1')
  })

  it('建立成功後顯示狀態是已預約的預約', async () => {
    post.mockResolvedValue({ data: createdBooking, response: { status: 201 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="subject"]').setValue('週會')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(post).toHaveBeenCalledWith('/bookings', {
      body: {
        roomId: 'r1',
        start: '2026-11-20T01:00:00.000Z',
        end: '2026-11-20T02:00:00.000Z',
        subject: '週會',
        expectedAttendees: 4,
      },
      params: { header: { 'Idempotency-Key': expect.any(String) } },
    })
    const text = wrapper.find('[data-testid="created"]').text()
    expect(text).toContain('預約成功')
    expect(text).toContain('09:00–10:00')
    expect(text).toContain('已預約')
  })

  it('時段重疊時保留表單內容，在時段下方顯示擋住的預約並附時程連結', async () => {
    post.mockResolvedValue({
      error: {
        detail: '該時段已被預約',
        conflictingBooking: {
          id: 'b0',
          subject: '面試',
          organizer: { id: 'e2', displayName: 'Bob' },
          start: '2026-11-20T01:00:00Z',
          end: '2026-11-20T02:00:00Z',
        },
      },
      response: { status: 409 },
    })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="subject"]').setValue('週會')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    const conflict = wrapper.find('[data-testid="conflict"]')
    expect(conflict.text()).toContain('該時段已被預約')
    expect(conflict.text()).toContain('面試')
    expect(conflict.text()).toContain('Bob')
    expect(conflict.text()).toContain('09:00–10:00')
    expect(conflict.find('a').attributes('href')).toBe('/rooms/r1/schedule?date=2026-11-20')
    // 表單內容還在
    expect((wrapper.find('[data-testid="subject"]').element as HTMLInputElement).value).toBe('週會')
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('09:00')
  })

  it('其他錯誤直接顯示後端的 detail', async () => {
    post.mockResolvedValue({
      error: { detail: '預計人數 20 超過容量 12' },
      response: { status: 422 },
    })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="subject"]').setValue('週會')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('[data-testid="error"]').text()).toBe('預計人數 20 超過容量 12')
  })

  it('網路失敗後再按一次送出，用的是同一把 Idempotency-Key', async () => {
    post.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    post.mockResolvedValueOnce({ data: createdBooking, response: { status: 201 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="subject"]').setValue('週會')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('[data-testid="error"]').text()).toContain('無法連線')

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(post).toHaveBeenCalledTimes(2)
    expect(keyOf(1)).toBe(keyOf(0))
    expect(wrapper.find('[data-testid="created"]').exists()).toBe(true)
  })

  it('內容改了又改回來，重試仍然用原本那把 key；內容不同就換新的', async () => {
    post.mockRejectedValue(new TypeError('Failed to fetch'))
    const wrapper = await mountPage()
    const subject = wrapper.find('[data-testid="subject"]')
    await subject.setValue('週會')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    await subject.setValue('面試')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    await subject.setValue('週會')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(keyOf(1)).not.toBe(keyOf(0))
    expect(keyOf(2)).toBe(keyOf(0))
  })

  it('送出期間按鈕停用，連按兩次只會送出一次', async () => {
    let resolve!: (v: unknown) => void
    post.mockReturnValue(new Promise((r) => (resolve = r)))
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="subject"]').setValue('週會')
    await wrapper.find('form').trigger('submit')
    await wrapper.find('form').trigger('submit')

    expect(post).toHaveBeenCalledTimes(1)
    expect(wrapper.find('[data-testid="submit"]').attributes('disabled')).toBeDefined()

    resolve({ data: createdBooking, response: { status: 201 } })
    await flushPromises()
    expect(wrapper.find('[data-testid="created"]').exists()).toBe(true)
  })
})
