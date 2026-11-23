import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import MyBookingsView from './MyBookingsView.vue'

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
  { id: 'r2', name: '小會議室', capacity: 4, isActive: true, equipment: [] },
]

// 「現在」固定在 2026-11-20 09:00（台北）= 01:00Z
const NOW = new Date('2026-11-20T01:00:00Z')

function booking(over: Record<string, unknown> = {}) {
  return {
    id: 'b1',
    room: { id: 'r1', name: '大會議室' },
    organizer: { id: 'e1', displayName: 'Alice' },
    subject: '週會',
    expectedAttendees: 4,
    start: '2026-11-20T03:00:00Z', // 11:00 台北，還沒進報到時窗
    end: '2026-11-20T04:00:00Z',
    status: 'confirmed',
    cancellation: null,
    ...over,
  }
}

function paged(items: unknown[], extra: Record<string, unknown> = {}) {
  return { items, page: 1, pageSize: 20, totalCount: items.length, hasNextPage: false, hasPreviousPage: false, ...extra }
}

function respond(items: unknown[], extra: Record<string, unknown> = {}) {
  get.mockImplementation(async (path: string) => {
    if (path === '/booking-rules') return { data: rules }
    if (path === '/rooms') return { data: rooms }
    return { data: paged(items, extra) }
  })
}

async function mountPage() {
  const pinia = createPinia()
  setActivePinia(pinia)
  useSessionStore().status = 'employee'
  const router = createAppRouter(createMemoryHistory())
  await router.push('/bookings/mine')
  await router.isReady()
  const wrapper = mount(MyBookingsView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return wrapper
}

describe('我的預約', () => {
  beforeEach(() => {
    get.mockReset()
    post.mockReset()
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => vi.useRealTimers())

  it('列出所有狀態，已取消的看得到取消者和原因', async () => {
    respond([
      booking(),
      booking({ id: 'b2', status: 'checked_in' }),
      booking({
        id: 'b3',
        status: 'cancelled',
        cancellation: { cancelledBy: { id: 'e1', displayName: 'Alice' }, cancelledAt: '2026-11-19T00:00:00Z', reason: '改天再開' },
      }),
      booking({ id: 'b4', status: 'released' }),
    ])
    const wrapper = await mountPage()
    const rows = wrapper.findAll('[data-testid="booking"]')
    expect(rows.map((r) => r.find('[data-testid="status"]').text())).toEqual(['已預約', '已報到', '已取消', '已釋放'])
    expect(rows[2].find('[data-testid="cancellation"]').text()).toContain('Alice')
    expect(rows[2].find('[data-testid="cancellation"]').text()).toContain('改天再開')
    expect(rows[0].text()).toContain('11:00–12:00')
  })

  it('一頁 20 筆，有上一頁和下一頁', async () => {
    respond([booking()], { hasNextPage: true, totalCount: 25 })
    const wrapper = await mountPage()
    expect(get).toHaveBeenCalledWith('/bookings/mine', { params: { query: { page: 1, pageSize: 20 } } })
    expect(wrapper.find('[data-testid="prev"]').attributes('disabled')).toBeDefined()

    await wrapper.find('[data-testid="next"]').trigger('click')
    await flushPromises()
    expect(get).toHaveBeenLastCalledWith('/bookings/mine', { params: { query: { page: 2, pageSize: 20 } } })
  })

  it('還沒進報到時窗的預約看不到報到按鈕，但能改期和取消', async () => {
    respond([booking()])
    const wrapper = await mountPage()
    expect(wrapper.find('[data-testid="check-in"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="reschedule"]').exists()).toBe(true)
    expect(wrapper.find('[data-testid="cancel"]').exists()).toBe(true)
  })

  it('已報到的看不到取消和改期按鈕', async () => {
    respond([booking({ status: 'checked_in', start: '2026-11-20T01:05:00Z' })])
    const wrapper = await mountPage()
    expect(wrapper.find('[data-testid="check-in"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="cancel"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="reschedule"]').exists()).toBe(false)
  })

  it('已經開始的看不到改期按鈕，但還能報到和取消', async () => {
    respond([booking({ start: '2026-11-20T00:55:00Z', end: '2026-11-20T02:00:00Z' })])
    const wrapper = await mountPage()
    expect(wrapper.find('[data-testid="reschedule"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="check-in"]').exists()).toBe(true)
    expect(wrapper.find('[data-testid="cancel"]').exists()).toBe(true)
  })

  it('報到成功後重新載入', async () => {
    respond([booking({ start: '2026-11-20T01:05:00Z' })])
    post.mockResolvedValue({ response: { ok: true, status: 200 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/check-in', { params: { path: { id: 'b1' } } })
    expect(get.mock.calls.filter((c) => c[0] === '/bookings/mine')).toHaveLength(2)
  })

  it('報到被後端擋下時顯示 detail', async () => {
    respond([booking({ start: '2026-11-20T01:05:00Z' })])
    post.mockResolvedValue({ error: { detail: '預約已被釋放' }, response: { ok: false, status: 409 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="action-error"]').text()).toBe('預約已被釋放')
  })

  it('取消：原因選填，成功後關掉對話框並重新載入', async () => {
    respond([booking()])
    post.mockResolvedValue({ response: { ok: true, status: 200 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="cancel"]').trigger('click')
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(true)

    await wrapper.find('[data-testid="cancel-confirm"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/cancel', { params: { path: { id: 'b1' } }, body: { reason: null } })
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
  })

  it('取消時填了原因會一起送出', async () => {
    respond([booking()])
    post.mockResolvedValue({ response: { ok: true, status: 200 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="cancel"]').trigger('click')
    await wrapper.find('[data-testid="cancel-reason"]').setValue('改天再開')
    await wrapper.find('[data-testid="cancel-confirm"]').trigger('click')
    await flushPromises()
    expect(post.mock.calls[0][1].body).toEqual({ reason: '改天再開' })
  })

  it('過了截止點才取消，對話框顯示「預約已被釋放」', async () => {
    respond([booking({ start: '2026-11-20T00:50:00Z', end: '2026-11-20T02:00:00Z' })])
    post.mockResolvedValue({ error: { detail: '預約已被釋放' }, response: { ok: false, status: 409 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="cancel"]').trigger('click')
    await wrapper.find('[data-testid="cancel-confirm"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="cancel-error"]').text()).toBe('預約已被釋放')
  })
})

describe('改期', () => {
  beforeEach(() => {
    get.mockReset()
    post.mockReset()
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => vi.useRealTimers())

  async function openReschedule() {
    respond([booking()])
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="reschedule"]').trigger('click')
    await flushPromises()
    return wrapper
  }

  it('帶入現值，主題唯讀', async () => {
    const wrapper = await openReschedule()
    expect((wrapper.find('[data-testid="room"]').element as HTMLSelectElement).value).toBe('r1')
    expect((wrapper.find('[data-testid="period-date"]').element as HTMLInputElement).value).toBe('2026-11-20')
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('11:00')
    expect((wrapper.find('[data-testid="period-end"]').element as HTMLSelectElement).value).toBe('12:00')
    expect((wrapper.find('[data-testid="attendees"]').element as HTMLInputElement).value).toBe('4')
    const subject = wrapper.find('[data-testid="subject"]')
    expect((subject.element as HTMLInputElement).value).toBe('週會')
    expect(subject.attributes('readonly')).toBeDefined()
  })

  it('改期送到同一筆預約的 reschedule 端點，成功後回到列表', async () => {
    post.mockResolvedValue({ response: { ok: true, status: 200 } })
    const wrapper = await openReschedule()
    await wrapper.find('[data-testid="room"]').setValue('r2')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/reschedule', {
      params: { path: { id: 'b1' } },
      body: {
        roomId: 'r2',
        start: '2026-11-20T03:00:00.000Z',
        end: '2026-11-20T04:00:00.000Z',
        expectedAttendees: 4,
      },
    })
    expect(wrapper.find('[data-testid="booking"]').exists()).toBe(true)
  })

  it('撞到別人時顯示擋住的預約，表單保留', async () => {
    post.mockResolvedValue({
      error: {
        detail: '該時段已被預約',
        conflictingBooking: {
          id: 'b0',
          subject: '面試',
          organizer: { id: 'e2', displayName: 'Bob' },
          start: '2026-11-20T03:00:00Z',
          end: '2026-11-20T04:00:00Z',
        },
      },
      response: { ok: false, status: 409 },
    })
    const wrapper = await openReschedule()
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    const conflict = wrapper.find('[data-testid="conflict"]')
    expect(conflict.text()).toContain('面試')
    expect(conflict.text()).toContain('Bob')
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('11:00')
  })
})
