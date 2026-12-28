import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import MyBookingsView from './MyBookingsView.vue'
import { blockOf, dragBooking } from '../test/dragBooking'
import { rules } from '../test/rules'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn(), POST: vi.fn() }, setUnauthorizedHandler: vi.fn() }))

const get = api.GET as unknown as ReturnType<typeof vi.fn>
const post = api.POST as unknown as ReturnType<typeof vi.fn>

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

// 預設掛清單模式；週檢視的測試自己給網址
async function mountPage(url = '/bookings/mine?date=2026-11-20&view=list') {
  const pinia = createPinia()
  setActivePinia(pinia)
  useSessionStore().status = 'employee'
  const router = createAppRouter(createMemoryHistory())
  await router.push(url)
  await router.isReady()
  const wrapper = mount(MyBookingsView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return Object.assign(wrapper, { router })
}

type Page = Awaited<ReturnType<typeof mountPage>>
const WEEK_URL = '/bookings/mine?date=2026-11-20&view=week'
const bookingQueries = () =>
  get.mock.calls.filter(([path]) => path === '/bookings/mine').map(([, options]) => options.params.query)

enableAutoUnmount(afterEach)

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

describe('我的預約：週檢視', () => {
  beforeEach(() => {
    get.mockReset()
    post.mockReset()
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => vi.useRealTimers())

  it('查網址日期那一週的全部狀態，事件看得到會議室、主題和台北時間', async () => {
    respond([booking(), booking({ id: 'b2', status: 'released', subject: '面試', room: { id: 'r2', name: '小會議室' } })])
    const wrapper = await mountPage(WEEK_URL)
    expect(bookingQueries()).toEqual([{ from: '2026-11-16', to: '2026-11-23', page: 1, pageSize: 100 }])
    expect(wrapper.find('[data-testid="week-label"]').text()).toBe('2026-11-16 – 2026-11-22')
    const events = wrapper.findAll('.fc-timeGridWeek-view .fc-event')
    expect(events).toHaveLength(2)
    const first = events.find((e) => e.text().includes('週會'))!
    expect(first.text()).toContain('大會議室')
    expect(first.text()).toContain('11:00')
    const released = events.find((e) => e.text().includes('面試'))!
    expect(released.text()).toContain('小會議室')
    expect(released.classes()).toContain('text-decoration-line-through')
  })

  it('上一週、下一週、今天改網址的日期並查那一週；同一週內換日期不重查', async () => {
    respond([])
    const wrapper = await mountPage(WEEK_URL)
    await wrapper.find('[data-testid="next-week"]').trigger('click')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query.date).toBe('2026-11-27')
    expect(bookingQueries().at(-1)).toEqual({ from: '2026-11-23', to: '2026-11-30', page: 1, pageSize: 100 })
    await wrapper.find('[data-testid="prev-week"]').trigger('click')
    await flushPromises()
    await wrapper.find('[data-testid="this-week"]').trigger('click')
    await flushPromises()
    await wrapper.find('[data-testid="calendar-date"]').setValue('2026-11-18')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query.date).toBe('2026-11-18')
    expect(bookingQueries()).toHaveLength(3)
  })

  it('沒有預約時週格線還在', async () => {
    respond([])
    const wrapper = await mountPage(WEEK_URL)
    expect(wrapper.find('.fc-timegrid-slot').exists()).toBe(true)
    expect(wrapper.find('[data-testid="empty"]').exists()).toBe(false)
  })

  it('載入失敗顯示後端的 detail，可以重試', async () => {
    get.mockImplementation(async (path: string) => {
      if (path === '/booking-rules') return { data: rules }
      return { error: { detail: '查詢失敗' }, response: { status: 500 } }
    })
    const wrapper = await mountPage(WEEK_URL)
    expect(wrapper.text()).toContain('查詢失敗')
    respond([booking()])
    await wrapper.find('[data-testid="retry"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('.fc-event').exists()).toBe(true)
  })
})

describe('我的預約：週檢視與清單', () => {
  const width = window.innerWidth
  beforeEach(() => {
    get.mockReset()
    post.mockReset()
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => {
    window.innerWidth = width
    vi.useRealTimers()
  })

  it('切到清單後改查分頁的完整歷史，收掉週切換，選擇記在網址', async () => {
    respond([booking()])
    const wrapper = await mountPage(WEEK_URL)
    await wrapper.find('[data-testid="mode-list"]').trigger('click')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query).toEqual({ date: '2026-11-20', view: 'list' })
    expect(bookingQueries().at(-1)).toEqual({ page: 1, pageSize: 20 })
    expect(wrapper.find('[data-testid="booking"]').exists()).toBe(true)
    expect(wrapper.find('.fc').exists()).toBe(false)
    expect(wrapper.find('[data-testid="week-label"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="next-week"]').exists()).toBe(false)
  })

  it('畫面窄於 md 時預設清單', async () => {
    window.innerWidth = 767
    respond([booking()])
    const wrapper = await mountPage('/bookings/mine')
    expect(wrapper.router.currentRoute.value.query).toEqual({ date: '2026-11-20', view: 'list' })
    expect(bookingQueries()).toEqual([{ page: 1, pageSize: 20 }])
  })

  it('一週拿不完時提示改用清單，清單模式不提示', async () => {
    respond([booking()], { hasNextPage: true, totalCount: 120 })
    const wrapper = await mountPage(WEEK_URL)
    expect(wrapper.find('[data-testid="too-many"]').text()).toBe('本週預約過多，請改用清單')
    await wrapper.find('[data-testid="mode-list"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="too-many"]').exists()).toBe(false)
  })

  it('一週拿得完時不提示', async () => {
    respond([booking()])
    const wrapper = await mountPage(WEEK_URL)
    expect(wrapper.find('[data-testid="too-many"]').exists()).toBe(false)
  })

  const mixed = () => [
    booking({ subject: '甲' }),
    booking({ id: 'b2', subject: '乙', status: 'checked_in' }),
    booking({ id: 'b3', subject: '丙', status: 'cancelled' }),
    booking({ id: 'b4', subject: '丁', status: 'released' }),
  ]
  const titles = (wrapper: Page) => wrapper.findAll('.fc-event-title').map((t) => t.text().split('・')[1]).sort()

  it('勾選隱藏已取消和已釋放後只剩有效預約，記在網址；取消勾選移除參數，都不重查', async () => {
    respond(mixed())
    const wrapper = await mountPage(WEEK_URL)
    expect(titles(wrapper)).toHaveLength(4)
    const toggle = wrapper.find('[data-testid="hide-inactive"]')

    await toggle.setValue(true)
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query.hideInactive).toBe('1')
    expect(titles(wrapper)).toEqual(['乙', '甲'])

    await toggle.setValue(false)
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query).not.toHaveProperty('hideInactive')
    expect(titles(wrapper)).toHaveLength(4)
    expect(bookingQueries()).toHaveLength(1)
  })

  it('網址帶隱藏參數時一進來就是勾選的；清單模式沒有這個勾選，列出全部', async () => {
    respond(mixed())
    const wrapper = await mountPage(`${WEEK_URL}&hideInactive=1`)
    expect((wrapper.find('[data-testid="hide-inactive"]').element as HTMLInputElement).checked).toBe(true)
    expect(titles(wrapper)).toHaveLength(2)
    await wrapper.find('[data-testid="mode-list"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="hide-inactive"]').exists()).toBe(false)
    expect(wrapper.findAll('[data-testid="booking"]')).toHaveLength(4)
  })
})

describe('我的預約：詳細內容', () => {
  beforeEach(() => {
    get.mockReset()
    post.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => vi.useRealTimers())

  // 進了報到時窗（09:05 台北開始），但還沒開始
  const checkInable = { start: '2026-11-20T01:05:00Z', end: '2026-11-20T02:00:00Z' }

  async function openFromWeek(url = WEEK_URL) {
    const wrapper = await mountPage(url)
    await wrapper.find('.fc-event').trigger('click')
    return wrapper
  }
  const modal = (wrapper: Page) => wrapper.find('[data-testid="modal"]')
  const actionIds = (wrapper: Page) =>
    ['check-in', 'reschedule', 'cancel'].filter((id) => modal(wrapper).find(`[data-testid="${id}"]`).exists())

  it('點週檢視的 Booking 看到主題、會議室、台北時間的時段、狀態和預計人數', async () => {
    respond([booking()])
    const wrapper = await openFromWeek()
    const text = modal(wrapper).text()
    expect(text).toContain('週會')
    expect(text).toContain('大會議室')
    expect(text).toContain('2026-11-20 11:00–12:00')
    expect(text).toContain('已預約')
    expect(text).toMatch(/預計人數\s*4/)
    expect(text).not.toContain('取消者')
    await wrapper.find('[data-testid="modal-close"]').trigger('click')
    expect(modal(wrapper).exists()).toBe(false)
  })

  it('已取消的再顯示取消者和原因', async () => {
    respond([
      booking({
        status: 'cancelled',
        cancellation: { cancelledBy: { id: 'e9', displayName: 'Dave' }, cancelledAt: '2026-11-19T00:00:00Z', reason: '會議室維修' },
      }),
    ])
    const text = modal(await openFromWeek()).text()
    expect(text).toMatch(/取消者\s*Dave/)
    expect(text).toMatch(/原因\s*會議室維修/)
  })

  it('清單模式點主題也開同一個 Modal', async () => {
    respond([booking()])
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="open-booking"]').trigger('click')
    expect(modal(wrapper).text()).toMatch(/預計人數\s*4/)
  })

  it.each([
    ['還沒進報到時窗的已預約', {}, ['reschedule', 'cancel']],
    ['時窗內、還沒開始', checkInable, ['check-in', 'reschedule', 'cancel']],
    ['已經開始', { start: '2026-11-20T00:55:00Z', end: '2026-11-20T02:00:00Z' }, ['check-in', 'cancel']],
    ['已報到', { ...checkInable, status: 'checked_in' }, []],
    ['已取消', { status: 'cancelled' }, []],
    ['已釋放', { status: 'released' }, []],
  ])('按鈕：%s', async (_name, over, expected) => {
    respond([booking(over)])
    const wrapper = await openFromWeek()
    expect(actionIds(wrapper)).toEqual(expected)
    expect(modal(wrapper).find('.modal-footer').exists()).toBe(expected.length > 0)
  })

  it('報到成功後重新載入，Modal 顯示新狀態', async () => {
    respond([booking(checkInable)])
    const wrapper = await openFromWeek()
    respond([booking({ ...checkInable, status: 'checked_in' })])
    await modal(wrapper).find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/check-in', { params: { path: { id: 'b1' } } })
    expect(bookingQueries()).toHaveLength(2)
    expect(modal(wrapper).text()).toContain('已報到')
    expect(actionIds(wrapper)).toEqual([])
  })

  it('報到後重新載入完之前，Modal 的報到按鈕不能再按', async () => {
    respond([booking(checkInable)])
    const wrapper = await openFromWeek()
    get.mockImplementation(() => new Promise(() => {}))
    const button = () => modal(wrapper).find('[data-testid="check-in"]')
    await button().trigger('click')
    await flushPromises()
    expect((button().element as HTMLButtonElement).disabled).toBe(true)
    await button().trigger('click')
    expect(post).toHaveBeenCalledTimes(1)
  })

  it('報到被擋時 Modal 內顯示後端的 detail，勾了隱藏、重新載入後變已釋放也不會消失', async () => {
    respond([booking(checkInable)])
    post.mockResolvedValue({ error: { detail: '預約已被釋放' }, response: { ok: false, status: 409 } })
    const wrapper = await openFromWeek(`${WEEK_URL}&hideInactive=1`)
    respond([booking({ ...checkInable, status: 'released' })])
    await modal(wrapper).find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    expect(modal(wrapper).find('[data-testid="modal-error"]').text()).toBe('預約已被釋放')
    expect(modal(wrapper).text()).toContain('已釋放')
    // 只顯示一份；關掉再開是乾淨的
    expect(wrapper.find('[data-testid="action-error"]').exists()).toBe(false)
  })

  it('關掉 Modal 後不留舊的錯誤訊息', async () => {
    respond([booking(checkInable)])
    post.mockResolvedValue({ error: { detail: '預約已被釋放' }, response: { ok: false, status: 409 } })
    const wrapper = await openFromWeek()
    await modal(wrapper).find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    await wrapper.find('[data-testid="modal-close"]').trigger('click')
    expect(wrapper.find('[data-testid="action-error"]').exists()).toBe(false)
  })

  it('取消：只留取消對話框，成功後重新載入週檢視', async () => {
    respond([booking()])
    const wrapper = await openFromWeek()
    await modal(wrapper).find('[data-testid="cancel"]').trigger('click')
    expect(wrapper.findAll('[data-testid="modal"]')).toHaveLength(1)
    await wrapper.find('[data-testid="cancel-confirm"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/cancel', { params: { path: { id: 'b1' } }, body: { reason: null } })
    expect(modal(wrapper).exists()).toBe(false)
    expect(bookingQueries()).toHaveLength(2)
  })

  it('改期：進改期表單，回來還是同一週的週檢視', async () => {
    respond([booking()])
    const wrapper = await openFromWeek()
    await modal(wrapper).find('[data-testid="reschedule"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('h1').text()).toBe('改期')
    expect((wrapper.find('[data-testid="period-start"]').element as HTMLSelectElement).value).toBe('11:00')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('h1').text()).toBe('我的預約')
    expect(wrapper.find('.fc-timeGridWeek-view .fc-event').exists()).toBe(true)
    expect(bookingQueries().at(-1)).toEqual({ from: '2026-11-16', to: '2026-11-23', page: 1, pageSize: 100 })
  })
})

describe('我的預約：清單的日期篩選', () => {
  const LIST_URL = '/bookings/mine?date=2026-11-20&view=list'
  beforeEach(() => {
    get.mockReset()
    post.mockReset()
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => vi.useRealTimers())

  const input = (wrapper: Page, id: 'from' | 'to') => wrapper.find(`[data-testid="filter-${id}"]`)
  async function fill(wrapper: Page, id: 'from' | 'to', value: string) {
    await input(wrapper, id).setValue(value)
    await flushPromises()
  }

  it('起訖日期記在網址，畫面的訖日包含當天，送出時換成半開區間的 to', async () => {
    respond([booking()])
    const wrapper = await mountPage(LIST_URL)
    await fill(wrapper, 'from', '2026-11-01')
    expect(bookingQueries().at(-1)).toEqual({ page: 1, pageSize: 20, from: '2026-11-01' })
    await fill(wrapper, 'to', '2026-11-30')
    expect(wrapper.router.currentRoute.value.query).toMatchObject({ from: '2026-11-01', to: '2026-11-30' })
    expect(bookingQueries().at(-1)).toEqual({ page: 1, pageSize: 20, from: '2026-11-01', to: '2026-12-01' })
    expect(bookingQueries()).toHaveLength(3)
  })

  it('只帶訖日；起訖同一天也查得到那一天', async () => {
    respond([booking()])
    const wrapper = await mountPage(`${LIST_URL}&to=2026-12-31`)
    expect(bookingQueries()).toEqual([{ page: 1, pageSize: 20, to: '2027-01-01' }])
    await fill(wrapper, 'from', '2026-12-31')
    expect(bookingQueries().at(-1)).toEqual({ page: 1, pageSize: 20, from: '2026-12-31', to: '2027-01-01' })
  })

  it('清空日期會移除網址參數', async () => {
    respond([booking()])
    const wrapper = await mountPage(`${LIST_URL}&from=2026-11-01&to=2026-11-30`)
    expect((input(wrapper, 'from').element as HTMLInputElement).value).toBe('2026-11-01')
    expect((input(wrapper, 'to').element as HTMLInputElement).value).toBe('2026-11-30')
    await fill(wrapper, 'from', '')
    expect(wrapper.router.currentRoute.value.query).not.toHaveProperty('from')
    await fill(wrapper, 'to', '')
    expect(wrapper.router.currentRoute.value.query).not.toHaveProperty('to')
    expect(bookingQueries().at(-1)).toEqual({ page: 1, pageSize: 20 })
  })

  it('換頁保留篩選；篩選改變回到第一頁，只查一次', async () => {
    respond([booking()], { hasNextPage: true, totalCount: 45 })
    const wrapper = await mountPage(`${LIST_URL}&from=2026-11-01`)
    await wrapper.find('[data-testid="next"]').trigger('click')
    await flushPromises()
    expect(bookingQueries().at(-1)).toEqual({ page: 2, pageSize: 20, from: '2026-11-01' })
    await fill(wrapper, 'to', '2026-11-30')
    expect(bookingQueries().at(-1)).toEqual({ page: 1, pageSize: 20, from: '2026-11-01', to: '2026-12-01' })
    expect(bookingQueries()).toHaveLength(3)
  })

  it('不合法的日期當作沒帶', async () => {
    respond([booking()])
    await mountPage(`${LIST_URL}&from=abc&to=2026-02-30`)
    expect(bookingQueries()).toEqual([{ page: 1, pageSize: 20 }])
  })

  it('篩選後沒有資料時說明是這段期間沒有', async () => {
    respond([])
    const wrapper = await mountPage(`${LIST_URL}&from=2026-11-01`)
    expect(wrapper.find('[data-testid="empty"]').text()).toBe('這段期間沒有預約')
  })

  it('起日晚於訖日時顯示後端的 detail，日期欄位還在可以改', async () => {
    get.mockImplementation(async (path: string) => {
      if (path === '/booking-rules') return { data: rules }
      return { error: { detail: 'from 必須早於 to' }, response: { status: 400 } }
    })
    const wrapper = await mountPage(`${LIST_URL}&from=2026-11-30&to=2026-11-01`)
    expect(wrapper.text()).toContain('from 必須早於 to')
    respond([booking()])
    await fill(wrapper, 'to', '2026-12-31')
    expect(wrapper.find('[data-testid="booking"]').exists()).toBe(true)
  })

  it('日期篩選只影響清單：週檢視照週查，離開這一頁不再查', async () => {
    respond([booking()])
    const wrapper = await mountPage(`${WEEK_URL}&from=2026-01-01`)
    expect(bookingQueries()).toEqual([{ from: '2026-11-16', to: '2026-11-23', page: 1, pageSize: 100 }])
    expect(input(wrapper, 'from').exists()).toBe(false)
    await wrapper.find('[data-testid="mode-list"]').trigger('click')
    await flushPromises()
    const count = bookingQueries().length
    await wrapper.router.push('/rooms')
    await flushPromises()
    expect(bookingQueries()).toHaveLength(count)
  })
})

describe('我的預約：拖拉既有 Booking 改期', () => {
  const MOVED = { start: '2026-11-20T06:00:00.000Z', end: '2026-11-20T07:00:00.000Z' }

  beforeEach(() => {
    get.mockReset()
    post.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
    vi.useFakeTimers({ toFake: ['Date'], now: NOW })
  })
  afterEach(() => vi.useRealTimers())

  it('只有已預約、還沒開始的拖得動', async () => {
    respond([
      booking(),
      booking({ id: 'b2', status: 'checked_in' }),
      booking({ id: 'b3', status: 'cancelled' }),
      booking({ id: 'b4', status: 'released' }),
      booking({ id: 'b5', start: '2026-11-20T00:55:00Z', end: '2026-11-20T02:00:00Z' }),
    ])
    const wrapper = await mountPage(WEEK_URL)
    expect(['b1', 'b2', 'b3', 'b4', 'b5'].map((id) => blockOf(wrapper, id)?.editable)).toEqual([true, false, false, false, false])
  })

  it('確認後用這筆 Booking 自己的會議室送出，並重新載入', async () => {
    respond([booking({ room: { id: 'r2', name: '小會議室' } })])
    const wrapper = await mountPage(WEEK_URL)
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end)
    const modal = wrapper.find('[data-testid="modal"]')
    expect(modal.text()).toContain('小會議室')
    expect(modal.find('[data-testid="move-from"]').text()).toBe('2026-11-20 11:00–12:00')
    expect(modal.find('[data-testid="move-to"]').text()).toBe('2026-11-20 14:00–15:00')
    await modal.find('[data-testid="move-confirm"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledExactlyOnceWith('/bookings/{id}/reschedule', {
      params: { path: { id: 'b1' } },
      body: { roomId: 'r2', ...MOVED, expectedAttendees: null },
    })
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(bookingQueries()).toHaveLength(2)
  })

  it('被擋下後開改期表單：帶入剛拖的時段，其餘是現值，不必再查一次', async () => {
    respond([booking()])
    post.mockResolvedValue({ error: { detail: '超過會議室容量' }, response: { ok: false, status: 422 } })
    const wrapper = await mountPage(WEEK_URL)
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end)
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="move-error"]').text()).toBe('超過會議室容量')
    expect(bookingQueries()).toHaveLength(2)
    await wrapper.find('[data-testid="move-form"]').trigger('click')
    await flushPromises()
    const value = (id: string) => (wrapper.find(`[data-testid="${id}"]`).element as HTMLInputElement).value
    expect(value('room')).toBe('r1')
    expect(value('attendees')).toBe('4')
    expect(value('period-date')).toBe('2026-11-20')
    expect(value('period-start')).toBe('14:00')
    expect(value('period-end')).toBe('15:00')
    expect(bookingQueries()).toHaveLength(2)
  })
})
