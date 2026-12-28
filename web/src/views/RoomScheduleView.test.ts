import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import FullCalendar from '@fullcalendar/vue3'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import RoomScheduleView from './RoomScheduleView.vue'
import { eventOf, dragBooking } from '../test/dragBooking'
import { rules } from '../test/rules'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn(), POST: vi.fn() }, setUnauthorizedHandler: vi.fn() }))

const get = api.GET as unknown as ReturnType<typeof vi.fn>
const post = api.POST as unknown as ReturnType<typeof vi.fn>

const room = { id: 'r1', name: '大會議室', capacity: 12, isActive: true, equipment: [] }

// 2026-11-20 是週五，台北時間 09:00–10:30
function item(id: string, organizerId = 'other', status = 'confirmed', start = '2026-11-20T01:00:00Z') {
  return {
    id,
    period: { start, end: new Date(new Date(start).getTime() + 90 * 60_000).toISOString() },
    subject: `主題 ${id}`,
    organizer: { id: organizerId, displayName: `預約人 ${organizerId}` },
    status,
  }
}

// 我的預約端點上同一筆 Booking 的樣子：改期要的預計人數只有這裡有
function mine(id: string) {
  const { period, ...rest } = item(id, 'me')
  return { ...rest, ...period, room: { id: room.id, name: room.name }, expectedAttendees: 7, cancellation: null }
}

function serve(items: unknown[]) {
  get.mockImplementation(async (path: string) => {
    if (path === '/bookings/mine') return { data: { items: [mine('b1')] } }
    if (path === '/rooms') return { data: [room] }
    if (path === '/booking-rules') return { data: rules }
    return { data: items }
  })
}

async function mountPage({ role = 'employee', url = '/rooms/r1/schedule?date=2026-11-20' } = {}) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const session = useSessionStore()
  session.status = 'employee'
  session.me = { id: 'me', email: 'me@x.y', displayName: 'Me', role }
  const router = createAppRouter(createMemoryHistory())
  await router.push(url)
  await router.isReady()
  const wrapper = mount(RoomScheduleView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return Object.assign(wrapper, { router })
}

const scheduleQueries = () =>
  get.mock.calls.filter(([path]) => path === '/rooms/{id}/schedule').map(([, options]) => options.params.query)

enableAutoUnmount(afterEach)

beforeEach(() => {
  // 只假造 Date：固定「現在」在那一週的週一凌晨，計時器照常運作
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-11-16T00:00:00+08:00'))
  get.mockReset()
  post.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
  serve([])
})
afterEach(() => vi.useRealTimers())

describe('會議室時程：週檢視', () => {
  it('網址的日期決定看哪一週，一次查週一到下週一', async () => {
    serve([item('b1')])
    const wrapper = await mountPage()
    expect(wrapper.find('h1').text()).toBe('大會議室')
    expect(wrapper.find('[data-testid="week-label"]').text()).toBe('2026-11-16 – 2026-11-22')
    expect(wrapper.find('.fc-timeGridWeek-view').exists()).toBe(true)
    const event = wrapper.find('.fc-event').text()
    expect(event).toContain('09:00')
    expect(event).toContain('主題 b1')
    expect(get).toHaveBeenCalledWith('/rooms/{id}/schedule', {
      params: { path: { id: 'r1' }, query: { from: '2026-11-16', to: '2026-11-23' } },
    })
  })

  it('日期落在不開放的週日，仍顯示包含它的那一週', async () => {
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-22' })
    const days = wrapper.findAll('th.fc-col-header-cell').map((th) => th.attributes('data-date'))
    expect(days).toEqual(['2026-11-16', '2026-11-17', '2026-11-18', '2026-11-19', '2026-11-20'])
  })
})

describe('會議室時程：切換週', () => {
  it('上一週、下一週改網址的日期並查那一週', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="next-week"]').trigger('click')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query.date).toBe('2026-11-27')
    expect(scheduleQueries().at(-1)).toEqual({ from: '2026-11-23', to: '2026-11-30' })

    await wrapper.find('[data-testid="prev-week"]').trigger('click')
    await flushPromises()
    await wrapper.find('[data-testid="prev-week"]').trigger('click')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query.date).toBe('2026-11-13')
    expect(wrapper.find('[data-testid="week-label"]').text()).toBe('2026-11-09 – 2026-11-15')
  })

  it('今天回到包含今天的那一週', async () => {
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-12-30' })
    await wrapper.find('[data-testid="this-week"]').trigger('click')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query.date).toBe('2026-11-16')
    expect(scheduleQueries().at(-1)).toEqual({ from: '2026-11-16', to: '2026-11-23' })
  })

  it('直接選日期跳到包含它的那一週，同一週內換日期不重新查', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="calendar-date"]').setValue('2026-11-18')
    await flushPromises()
    expect(scheduleQueries()).toHaveLength(1)
    await wrapper.find('[data-testid="calendar-date"]').setValue('2027-01-01')
    await flushPromises()
    expect(scheduleQueries().at(-1)).toEqual({ from: '2026-12-28', to: '2027-01-04' })
  })

  it('網址沒有日期或日期不合法時用今天，並寫回網址', async () => {
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=abc' })
    expect(wrapper.router.currentRoute.value.query).toEqual({ date: '2026-11-16', view: 'week' })
    expect(scheduleQueries()).toEqual([{ from: '2026-11-16', to: '2026-11-23' }])
  })
})

describe('會議室時程：週檢視與清單', () => {
  const width = window.innerWidth
  afterEach(() => (window.innerWidth = width))

  it('切到清單後列出同一週，選擇記在網址，不重新查', async () => {
    serve([item('b1')])
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="mode-list"]').trigger('click')
    await flushPromises()
    expect(wrapper.router.currentRoute.value.query).toEqual({ date: '2026-11-20', view: 'list' })
    expect(wrapper.find('.fc-listWeek-view').text()).toContain('主題 b1')
    expect(wrapper.find('.fc-listWeek-view').text()).toContain('09:00')
    expect(scheduleQueries()).toHaveLength(1)
  })

  it('畫面窄於 md 時預設清單', async () => {
    window.innerWidth = 767
    const wrapper = await mountPage()
    expect(wrapper.find('.fc-listWeek-view').exists()).toBe(true)
    expect(wrapper.router.currentRoute.value.query.view).toBe('list')
  })

  it('網址指定的模式優先於畫面寬度', async () => {
    window.innerWidth = 375
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-20&view=week' })
    expect(wrapper.find('.fc-timeGridWeek-view').exists()).toBe(true)
  })
})

describe('會議室時程：Booking', () => {
  async function openBooking(wrapper: Awaited<ReturnType<typeof mountPage>>) {
    await wrapper.find('.fc-event').trigger('click')
    return wrapper.find('[data-testid="modal"]')
  }

  it('自己的 Booking 標「我的」並加粗外框，別人的不標', async () => {
    serve([item('b1', 'me'), item('b2', 'other', 'checked_in', '2026-11-19T01:00:00Z')])
    const wrapper = await mountPage()
    const events = wrapper.findAll('.fc-event')
    const mine = events.find((e) => e.text().includes('主題 b1'))!
    const other = events.find((e) => e.text().includes('主題 b2'))!
    expect(mine.text()).toContain('我的')
    expect(mine.classes()).toContain('border-3')
    expect(other.text()).not.toContain('我的')
    expect(other.classes()).not.toContain('border-3')
  })

  it('點 Booking 看到主題、會議室、台北時間的時段、狀態和預約人', async () => {
    serve([item('b1')])
    const wrapper = await mountPage()
    const text = (await openBooking(wrapper)).text()
    expect(text).toContain('主題 b1')
    expect(text).toContain('大會議室')
    expect(text).toContain('2026-11-20 09:00–10:30')
    expect(text).toContain('已預約')
    expect(text).toContain('預約人 other')
    await wrapper.find('[data-testid="modal-close"]').trigger('click')
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
  })

  it('清單模式也能點 Booking 開 Modal', async () => {
    serve([item('b1')])
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-20&view=list' })
    expect((await openBooking(wrapper)).text()).toContain('預約人 other')
  })

  it.each([
    ['管理員看別人的已預約', 'admin', 'other', 'confirmed', true],
    ['管理員看自己的', 'admin', 'me', 'confirmed', false],
    ['管理員看別人已報到的', 'admin', 'other', 'checked_in', false],
    ['一般員工看別人的', 'employee', 'other', 'confirmed', false],
  ])('取消按鈕：%s', async (_name, role, organizerId, status, visible) => {
    serve([item('b1', organizerId, status)])
    const wrapper = await mountPage({ role })
    const modal = await openBooking(wrapper)
    expect(modal.find('[data-testid="admin-cancel"]').exists()).toBe(visible)
  })

  it('管理員取消：原因必填，取消後重新載入時程', async () => {
    serve([item('b1')])
    const wrapper = await mountPage({ role: 'admin' })
    await openBooking(wrapper)
    await wrapper.find('[data-testid="admin-cancel"]').trigger('click')
    // 只留取消的對話框，不疊兩層
    expect(wrapper.findAll('[data-testid="modal"]')).toHaveLength(1)
    const confirm = wrapper.find('[data-testid="cancel-confirm"]')
    expect((confirm.element as HTMLButtonElement).disabled).toBe(true)
    await wrapper.find('[data-testid="cancel-reason"]').setValue('會議室要維修')
    serve([])
    await confirm.trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/cancel', {
      params: { path: { id: 'b1' } },
      body: { reason: '會議室要維修' },
    })
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(wrapper.find('.fc-event').exists()).toBe(false)
  })

  it('取消被後端擋下時，顯示後端的 detail 並重新載入', async () => {
    serve([item('b1')])
    post.mockResolvedValue({ error: { detail: '預約已被釋放' }, response: { ok: false, status: 409 } })
    const wrapper = await mountPage({ role: 'admin' })
    await openBooking(wrapper)
    await wrapper.find('[data-testid="admin-cancel"]').trigger('click')
    await wrapper.find('[data-testid="cancel-reason"]').setValue('維修')
    await wrapper.find('[data-testid="cancel-confirm"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="cancel-error"]').text()).toBe('預約已被釋放')
    expect(scheduleQueries()).toHaveLength(2)
  })

  it('過了報到截止、還沒被釋放的預約，取消按鈕停用', async () => {
    serve([item('b1')])
    // 開始後 20 分鐘，超過報到截止的 15 分鐘
    vi.setSystemTime(new Date('2026-11-20T09:20:00+08:00'))
    const wrapper = await mountPage({ role: 'admin' })
    const modal = await openBooking(wrapper)
    const button = modal.find('[data-testid="admin-cancel"]')
    expect((button.element as HTMLButtonElement).disabled).toBe(true)
    await button.trigger('click')
    expect(wrapper.find('[data-testid="cancel-confirm"]').exists()).toBe(false)
    expect(post).not.toHaveBeenCalled()
  })
})

describe('會議室時程：自己的 Booking', () => {
  // 09:00 開始；報到時窗是 08:50（含）到 09:15（不含）
  const inCheckInWindow = () => vi.setSystemTime(new Date('2026-11-20T08:55:00+08:00'))

  async function openMine(options: Parameters<typeof mountPage>[0] = {}) {
    const wrapper = await mountPage(options)
    await wrapper.find('.fc-event').trigger('click')
    return wrapper
  }
  const buttons = (wrapper: Awaited<ReturnType<typeof mountPage>>) =>
    ['check-in', 'reschedule', 'cancel', 'admin-cancel'].filter((id) =>
      wrapper.find(`[data-testid="modal"] [data-testid="${id}"]`).exists(),
    )

  it.each([
    ['還沒進報到時窗', 'me', 'confirmed', '2026-11-16T00:00:00+08:00', ['reschedule', 'cancel']],
    ['在報到時窗內', 'me', 'confirmed', '2026-11-20T08:55:00+08:00', ['check-in', 'reschedule', 'cancel']],
    ['已經開始', 'me', 'confirmed', '2026-11-20T09:05:00+08:00', ['check-in', 'cancel']],
    ['已報到', 'me', 'checked_in', '2026-11-20T09:05:00+08:00', []],
    ['別人的', 'other', 'confirmed', '2026-11-20T08:55:00+08:00', []],
  ])('按鈕出現條件跟我的預約一樣：%s', async (_name, organizerId, status, at, visible) => {
    vi.setSystemTime(new Date(at))
    serve([item('b1', organizerId, status)])
    expect(buttons(await openMine())).toEqual(visible)
  })

  it('開著 Modal 時按鈕跟著時間更新', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'], now: new Date('2026-11-20T08:45:00+08:00') })
    serve([item('b1', 'me')])
    const wrapper = await openMine()
    expect(buttons(wrapper)).not.toContain('check-in')
    vi.advanceTimersByTime(5 * 60_000)
    await flushPromises()
    expect(buttons(wrapper)).toContain('check-in')
  })

  it('報到後重新載入，Modal 顯示新狀態', async () => {
    inCheckInWindow()
    serve([item('b1', 'me')])
    const wrapper = await openMine()
    serve([item('b1', 'me', 'checked_in')])
    await wrapper.find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/check-in', { params: { path: { id: 'b1' } } })
    expect(wrapper.find('[data-testid="modal"]').text()).toContain('已報到')
    expect(scheduleQueries()).toHaveLength(2)
  })

  it('報到被擋、重新載入後預約不在時程上，仍看得到後端的 detail', async () => {
    inCheckInWindow()
    serve([item('b1', 'me')])
    post.mockResolvedValue({ error: { detail: '預約已被釋放' }, response: { ok: false, status: 409 } })
    const wrapper = await openMine()
    serve([])
    await wrapper.find('[data-testid="check-in"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="action-error"]').text()).toBe('預約已被釋放')
  })

  it.each(['employee', 'admin'])('%s 取消自己的 Booking：原因選填，成功後重新載入', async (role) => {
    serve([item('b1', 'me')])
    const wrapper = await openMine({ role })
    await wrapper.find('[data-testid="cancel"]').trigger('click')
    expect(wrapper.findAll('[data-testid="modal"]')).toHaveLength(1)
    serve([])
    await wrapper.find('[data-testid="cancel-confirm"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/cancel', { params: { path: { id: 'b1' } }, body: { reason: null } })
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(wrapper.find('.fc-event').exists()).toBe(false)
  })
})

describe('會議室時程：改期自己的 Booking', () => {
  type Page = Awaited<ReturnType<typeof mountPage>>
  const mineQueries = () => get.mock.calls.filter(([path]) => path === '/bookings/mine').map(([, options]) => options.params.query)

  async function openReschedule(options: Parameters<typeof mountPage>[0] = {}) {
    serve([item('b1', 'me')])
    const wrapper = await mountPage(options)
    await wrapper.find('.fc-event').trigger('click')
    await wrapper.find('[data-testid="reschedule"]').trigger('click')
    await flushPromises()
    return wrapper
  }
  const value = (wrapper: Page, id: string) => (wrapper.find(`[data-testid="${id}"]`).element as HTMLInputElement).value

  it('按改期才去查我的預約拿當天那一筆，帶入現值', async () => {
    const wrapper = await openReschedule()
    expect(mineQueries()).toEqual([{ from: '2026-11-20', to: '2026-11-21', page: 1, pageSize: 100 }])
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(value(wrapper, 'room')).toBe('r1')
    expect(value(wrapper, 'period-date')).toBe('2026-11-20')
    expect(value(wrapper, 'period-start')).toBe('09:00')
    expect(value(wrapper, 'period-end')).toBe('10:30')
    expect(value(wrapper, 'attendees')).toBe('7')
    expect(wrapper.find('[data-testid="reschedule-back"]').text()).toBe('回到會議室時程')
  })

  it('改期成功後回到時程並重新載入', async () => {
    const wrapper = await openReschedule()
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/reschedule', {
      params: { path: { id: 'b1' } },
      body: { roomId: 'r1', start: '2026-11-20T01:00:00.000Z', end: '2026-11-20T02:30:00.000Z', expectedAttendees: 7 },
    })
    expect(wrapper.find('.fc').exists()).toBe(true)
    expect(scheduleQueries()).toHaveLength(2)
  })

  it('改期被後端擋下時顯示 detail，表單保留', async () => {
    post.mockResolvedValue({ error: { detail: '超過預約期限' }, response: { ok: false, status: 422 } })
    const wrapper = await openReschedule()
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('[data-testid="error"]').text()).toBe('超過預約期限')
  })

  it('撞到別人時點「看這間會議室當天的時程」會回到時程', async () => {
    post.mockResolvedValue({
      error: {
        detail: '該時段已被預約',
        conflictingBooking: {
          id: 'b0',
          subject: '面試',
          organizer: { id: 'other', displayName: 'Bob' },
          start: '2026-11-20T01:00:00Z',
          end: '2026-11-20T02:00:00Z',
        },
      },
      response: { ok: false, status: 409 },
    })
    const wrapper = await openReschedule({ url: '/rooms/r1/schedule?date=2026-11-20&view=week' })
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    // 擋住的那一筆是載入時程之後才建立的
    serve([item('b1', 'me'), item('b0', 'other', 'confirmed', '2026-11-19T01:00:00Z')])
    await wrapper.find('[data-testid="conflict"] a').trigger('click')
    await flushPromises()
    expect(wrapper.find('form').exists()).toBe(false)
    expect(wrapper.text()).toContain('主題 b0')
  })

  it('查不到那一筆的資料時，在 Modal 顯示後端的 detail', async () => {
    serve([item('b1', 'me')])
    const wrapper = await mountPage()
    await wrapper.find('.fc-event').trigger('click')
    get.mockResolvedValue({ error: { detail: '查詢失敗' }, response: { status: 500 } })
    await wrapper.find('[data-testid="reschedule"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="modal-error"]').text()).toBe('查詢失敗')
  })

  it('我的預約裡找不到那一筆時說明並重新載入時程', async () => {
    serve([item('b2', 'me')])
    const wrapper = await mountPage()
    await wrapper.find('.fc-event').trigger('click')
    await wrapper.find('[data-testid="reschedule"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="modal-error"]').text()).toBe('找不到這筆預約，時程已重新載入')
    expect(scheduleQueries()).toHaveLength(2)
  })

  it('查詢回來前就關掉 Modal，不會跳出改期表單', async () => {
    serve([item('b1', 'me')])
    const wrapper = await mountPage()
    await wrapper.find('.fc-event').trigger('click')
    let respond: (value: unknown) => void = () => {}
    get.mockReturnValue(new Promise((resolve) => (respond = resolve)))
    await wrapper.find('[data-testid="reschedule"]').trigger('click')
    await wrapper.find('[data-testid="modal-close"]').trigger('click')
    respond({ data: { items: [mine('b1')] } })
    await flushPromises()
    expect(wrapper.find('form').exists()).toBe(false)
  })
})

// 滑鼠拖拉在 jsdom 做不出來（交給 Playwright），這裡直接用 FullCalendar 的 API 選取
describe('會議室時程：拖拉空白時段', () => {
  const calendar = (wrapper: Awaited<ReturnType<typeof mountPage>>) => wrapper.findComponent(FullCalendar)

  it('選取後帶著會議室、台北日期和起訖時間到建立預約', async () => {
    const wrapper = await mountPage()
    calendar(wrapper).vm.getApi().select('2026-11-20T10:00:00+08:00', '2026-11-20T11:30:00+08:00')
    await flushPromises()
    const target = wrapper.router.currentRoute.value
    expect(target.name).toBe('booking-new')
    expect(target.query).toEqual({ roomId: 'r1', date: '2026-11-20', start: '10:00', end: '11:30' })
    // 離開後不再打時程端點
    expect(scheduleQueries()).toHaveLength(1)
  })

  it('不合法的範圍選不起來', async () => {
    vi.setSystemTime(new Date('2026-11-20T09:00:00+08:00'))
    const wrapper = await mountPage()
    const { selectable, selectAllow } = calendar(wrapper).props('options')!
    const allow = (start: string, end: string) =>
      selectAllow!(
        { start: new Date(`2026-11-20T${start}:00+08:00`), end: new Date(`2026-11-20T${end}:00+08:00`) } as never,
        null,
      )
    expect(selectable).toBe(true)
    expect(allow('10:00', '11:00')).toBe(true)
    expect(allow('08:00', '09:00')).toBe(false)
    expect(allow('10:00', '15:00')).toBe(false)
  })
})

describe('會議室時程：拖拉既有 Booking 改期', () => {
  const ORIGINAL = { start: '2026-11-20T01:00:00.000Z', end: '2026-11-20T02:30:00.000Z' }
  // 週四 13:00–14:30
  const MOVED = { start: '2026-11-19T05:00:00.000Z', end: '2026-11-19T06:30:00.000Z' }
  const dialog = (wrapper: Awaited<ReturnType<typeof mountPage>>) => wrapper.find('[data-testid="modal"]')

  async function drag(options: Parameters<typeof mountPage>[0] = {}) {
    serve([item('b1', 'me')])
    const wrapper = await mountPage(options)
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end)
    return wrapper
  }

  it.each([
    ['自己的、已預約、還沒開始', 'employee', 'me', 'confirmed', '2026-11-16T00:00:00+08:00', true],
    ['別人的', 'employee', 'other', 'confirmed', '2026-11-16T00:00:00+08:00', false],
    ['管理員看別人的', 'admin', 'other', 'confirmed', '2026-11-16T00:00:00+08:00', false],
    ['已經開始', 'employee', 'me', 'confirmed', '2026-11-20T09:05:00+08:00', false],
    ['已報到', 'employee', 'me', 'checked_in', '2026-11-20T08:55:00+08:00', false],
  ])('能不能拖：%s', async (_name, role, organizerId, status, at, editable) => {
    vi.setSystemTime(new Date(at))
    serve([item('b1', organizerId, status)])
    expect(eventOf(await mountPage({ role }), 'b1')?.editable).toBe(editable)
  })

  it('清單模式不能拖', async () => {
    serve([item('b1', 'me')])
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-20&view=list' })
    expect(eventOf(wrapper, 'b1')?.editable).toBe(false)
  })

  it('上緣和下緣都能拉，不合法的位置放不下去，但重疊不擋', async () => {
    serve([item('b1', 'me')])
    const wrapper = await mountPage()
    const options = wrapper.findComponent(FullCalendar).props('options')!
    expect(options.eventResizableFromStart).toBe(true)
    expect(options.eventOverlap).toBeUndefined()
    const allow = (start: string, end: string) =>
      options.eventAllow!({ start: new Date(start), end: new Date(end) } as never, null)
    expect(allow('2026-11-20T10:00:00+08:00', '2026-11-20T11:00:00+08:00')).toBe(true)
    expect(allow('2026-11-20T10:00:00+08:00', '2026-11-20T15:00:00+08:00')).toBe(false)
    expect(allow('2026-11-15T10:00:00+08:00', '2026-11-15T11:00:00+08:00')).toBe(false)
  })

  it.each(['eventDrop', 'eventResize'] as const)('%s 後先顯示原時段和新時段，還沒送出', async (handler) => {
    serve([item('b1', 'me')])
    const wrapper = await mountPage()
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end, handler)
    const text = dialog(wrapper).text()
    expect(text).toContain('主題 b1')
    expect(text).toContain('大會議室')
    expect(wrapper.find('[data-testid="move-from"]').text()).toBe('2026-11-20 09:00–10:30')
    expect(wrapper.find('[data-testid="move-to"]').text()).toBe('2026-11-19 13:00–14:30')
    expect(eventOf(wrapper, 'b1')).toMatchObject(MOVED)
    expect(post).not.toHaveBeenCalled()
  })

  it.each(['move-cancel', 'modal-close', 'esc', 'backdrop'])('用 %s 關閉時方塊回原位，沒有請求', async (how) => {
    const wrapper = await drag()
    if (how === 'esc') await dialog(wrapper).trigger('keydown', { key: 'Escape' })
    else if (how === 'backdrop') await dialog(wrapper).trigger('click')
    else await wrapper.find(`[data-testid="${how}"]`).trigger('click')
    await flushPromises()
    expect(dialog(wrapper).exists()).toBe(false)
    expect(eventOf(wrapper, 'b1')).toMatchObject(ORIGINAL)
    expect(post).not.toHaveBeenCalled()
    expect(scheduleQueries()).toHaveLength(1)
  })

  it('確認後送出新時段、不帶預計人數，成功就關閉並重新載入', async () => {
    const wrapper = await drag()
    let respond: (value: unknown) => void = () => {}
    get.mockImplementation((path: string) =>
      path === '/rooms' ? Promise.resolve({ data: [room] }) : new Promise((resolve) => (respond = resolve)),
    )
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledExactlyOnceWith('/bookings/{id}/reschedule', {
      params: { path: { id: 'b1' } },
      body: { roomId: 'r1', ...MOVED, expectedAttendees: null },
    })
    expect(dialog(wrapper).exists()).toBe(false)
    // 重新載入回來之前，方塊留在新位置，不閃回原位
    expect(eventOf(wrapper, 'b1')).toMatchObject(MOVED)
    respond({ data: [item('b1', 'me', 'confirmed', MOVED.start)] })
    await flushPromises()
    expect(eventOf(wrapper, 'b1')).toMatchObject(MOVED)
    expect(scheduleQueries()).toHaveLength(2)
    expect(get.mock.calls.some(([path]) => path === '/bookings/mine')).toBe(false)
  })

  it('送出中按鈕停用、關不掉', async () => {
    const wrapper = await drag()
    post.mockReturnValue(new Promise(() => {}))
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    for (const id of ['move-confirm', 'move-cancel'])
      expect(wrapper.find(`[data-testid="${id}"]`).attributes('disabled')).toBeDefined()
    await wrapper.find('[data-testid="modal-close"]').trigger('click')
    expect(dialog(wrapper).exists()).toBe(true)
    expect(eventOf(wrapper, 'b1')).toMatchObject(MOVED)
  })

  it('「現在」更新、別筆變成不能拖時，等待確認的方塊留在新位置', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'], now: new Date('2026-11-18T08:59:50+08:00') })
    // b2 在週三 09:00 開始，下一次更新就過了開始時間
    serve([item('b1', 'me'), item('b2', 'me', 'confirmed', '2026-11-18T01:00:00Z')])
    const wrapper = await mountPage()
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end)
    expect(eventOf(wrapper, 'b2')?.editable).toBe(true)
    vi.advanceTimersByTime(30_000)
    await flushPromises()
    expect(eventOf(wrapper, 'b2')?.editable).toBe(false)
    expect(eventOf(wrapper, 'b1')).toMatchObject(MOVED)
    expect(dialog(wrapper).exists()).toBe(true)
  })

  it('拖到一半時「現在」更新不重算事件，放開後才更新', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'], now: new Date('2026-11-18T08:59:50+08:00') })
    serve([item('b1', 'me'), item('b2', 'me', 'confirmed', '2026-11-18T01:00:00Z')])
    const wrapper = await mountPage()
    const options = () => wrapper.findComponent(FullCalendar).props('options')!
    options().eventDragStart!({} as never)
    vi.advanceTimersByTime(30_000)
    await flushPromises()
    expect(eventOf(wrapper, 'b2')?.editable).toBe(true)
    options().eventDragStop!({} as never)
    await flushPromises()
    expect(eventOf(wrapper, 'b2')?.editable).toBe(false)
  })

  it('等待確認時換週，對話框收掉、不送請求', async () => {
    const wrapper = await drag()
    await wrapper.router.push('/rooms/r1/schedule?date=2026-11-27&view=week')
    await flushPromises()
    expect(dialog(wrapper).exists()).toBe(false)
    expect(post).not.toHaveBeenCalled()
  })

  it('等待確認時在同一週內換日期，方塊回原位', async () => {
    const wrapper = await drag()
    await wrapper.router.push('/rooms/r1/schedule?date=2026-11-19&view=week')
    await flushPromises()
    expect(dialog(wrapper).exists()).toBe(false)
    expect(eventOf(wrapper, 'b1')).toMatchObject(ORIGINAL)
  })

  it.each([
    ['成功', { response: { ok: true, status: 200 } }],
    ['被擋下', { error: { detail: '該時段已被預約' }, response: { ok: false, status: 409 } }],
  ])('送出中換週：對話框收掉，回應%s後重新載入，不再跳出來', async (_name, response) => {
    const wrapper = await drag()
    let respond: (value: unknown) => void = () => {}
    post.mockReturnValue(new Promise((resolve) => (respond = resolve)))
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    await wrapper.router.push('/rooms/r1/schedule?date=2026-11-27&view=week')
    await flushPromises()
    expect(dialog(wrapper).exists()).toBe(false)
    expect(scheduleQueries()).toHaveLength(2)
    respond(response)
    await flushPromises()
    expect(dialog(wrapper).exists()).toBe(false)
    expect(scheduleQueries()).toHaveLength(3)
    expect(scheduleQueries().at(-1)).toEqual({ from: '2026-11-23', to: '2026-11-30' })
  })

  it('換會議室載入中拖到的是原本那間的 Booking，送出的也是原本那間', async () => {
    serve([item('b1', 'me')])
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-20&view=week' })
    get.mockReturnValue(new Promise(() => {}))
    await wrapper.router.push('/rooms/r2/schedule?date=2026-11-20&view=week')
    await flushPromises()
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end)
    expect(dialog(wrapper).text()).toContain('大會議室')
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    expect(post.mock.calls[0][1].body.roomId).toBe('r1')
  })

  it('改期成功後，重新載入回來之前不能再拖', async () => {
    const wrapper = await drag()
    let respond: (value: unknown) => void = () => {}
    get.mockImplementation((path: string) =>
      path === '/rooms' ? Promise.resolve({ data: [room] }) : new Promise((resolve) => (respond = resolve)),
    )
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    await flushPromises()
    expect(eventOf(wrapper, 'b1')).toEqual({ ...MOVED, editable: false })
    respond({ data: [item('b1', 'me', 'confirmed', MOVED.start)] })
    await flushPromises()
    expect(eventOf(wrapper, 'b1')).toEqual({ ...MOVED, editable: true })
  })

  it('送出中離開行事曆，回應回來不再查時程', async () => {
    const wrapper = await drag()
    let respond: (value: unknown) => void = () => {}
    post.mockReturnValue(new Promise((resolve) => (respond = resolve)))
    await wrapper.find('[data-testid="move-confirm"]').trigger('click')
    wrapper.unmount()
    respond({ response: { ok: true, status: 200 } })
    await flushPromises()
    expect(scheduleQueries()).toHaveLength(1)
  })
})

describe('會議室時程：拖拉改期失敗', () => {
  type Page = Awaited<ReturnType<typeof mountPage>>
  const ORIGINAL = { start: '2026-11-20T01:00:00.000Z', end: '2026-11-20T02:30:00.000Z' }
  // 週四 13:00–14:30
  const MOVED = { start: '2026-11-19T05:00:00.000Z', end: '2026-11-19T06:30:00.000Z' }
  const overlap = {
    error: {
      detail: '該時段已被預約',
      conflictingBooking: {
        id: 'b0',
        subject: '面試',
        organizer: { id: 'other', displayName: 'Bob' },
        start: '2026-11-19T05:30:00Z',
        end: '2026-11-19T06:00:00Z',
      },
    },
    response: { ok: false, status: 409 },
  }
  const find = (wrapper: Page, id: string) => wrapper.find(`[data-testid="${id}"]`)
  const value = (wrapper: Page, id: string) => (find(wrapper, id).element as HTMLInputElement).value

  async function dropAndConfirm(response: unknown, beforeConfirm: () => void = () => {}) {
    serve([item('b1', 'me')])
    if (response instanceof Error) post.mockRejectedValue(response)
    else post.mockResolvedValue(response)
    const wrapper = await mountPage()
    await dragBooking(wrapper, 'b1', MOVED.start, MOVED.end)
    beforeConfirm()
    await find(wrapper, 'move-confirm').trigger('click')
    await flushPromises()
    return wrapper
  }

  it('撞到別人：重新載入回來之前方塊就回原位，對話框顯示 detail 和擋住的 Booking', async () => {
    const wrapper = await dropAndConfirm(overlap, () => get.mockReturnValue(new Promise(() => {})))
    expect(eventOf(wrapper, 'b1')).toMatchObject(ORIGINAL)
    expect(scheduleQueries()).toHaveLength(2)
    const text = find(wrapper, 'move-error').text()
    expect(text).toContain('該時段已被預約')
    expect(text).toContain('2026-11-19 13:30–14:00')
    expect(text).toContain('面試')
    expect(text).toContain('Bob')
    // 還不知道最新狀態，先不給開表單
    expect(find(wrapper, 'move-form').exists()).toBe(false)
    expect(find(wrapper, 'move-confirm').exists()).toBe(false)
  })

  it.each([
    ['其他規則拒絕', { error: { detail: '超過會議室容量' }, response: { ok: false, status: 422 } }, '超過會議室容量'],
    ['連線失敗', new TypeError('Failed to fetch'), ''],
  ])('%s：回原位、重新載入，畫面是最新狀態', async (_name, response, message) => {
    const wrapper = await dropAndConfirm(response, () => serve([item('b1', 'me'), item('b9', 'other', 'confirmed', '2026-11-18T01:00:00Z')]))
    expect(find(wrapper, 'move-error').text()).toContain(message)
    expect(find(wrapper, 'move-error').text()).not.toBe('')
    expect(eventOf(wrapper, 'b1')).toMatchObject(ORIGINAL)
    expect(eventOf(wrapper, 'b9')).not.toBeNull()
    await find(wrapper, 'move-cancel').trigger('click')
    expect(find(wrapper, 'modal').exists()).toBe(false)
  })

  it('重新載入也失敗時，對話框和 detail 還在，不提供改期表單', async () => {
    const wrapper = await dropAndConfirm(overlap, () =>
      get.mockResolvedValue({ error: { detail: '查詢失敗' }, response: { status: 500 } }),
    )
    expect(wrapper.find('.fc').exists()).toBe(false)
    expect(find(wrapper, 'move-error').text()).toContain('該時段已被預約')
    expect(find(wrapper, 'move-form').exists()).toBe(false)
  })

  it('重新載入後已經不能改期，不提供改期表單', async () => {
    const wrapper = await dropAndConfirm(
      { error: { detail: '預約已取消' }, response: { ok: false, status: 409 } },
      () => serve([item('b1', 'me', 'cancelled')]),
    )
    expect(find(wrapper, 'move-error').text()).toContain('預約已取消')
    expect(find(wrapper, 'move-form').exists()).toBe(false)
  })

  it('開改期表單：用原本的日期查預計人數，帶入剛拖的時段', async () => {
    const wrapper = await dropAndConfirm(overlap)
    await find(wrapper, 'move-form').trigger('click')
    await flushPromises()
    const query = get.mock.calls.find(([path]) => path === '/bookings/mine')![1].params.query
    expect(query).toEqual({ from: '2026-11-20', to: '2026-11-21', page: 1, pageSize: 100 })
    expect(find(wrapper, 'modal').exists()).toBe(false)
    expect(value(wrapper, 'room')).toBe('r1')
    expect(value(wrapper, 'subject')).toBe('主題 b1')
    expect(value(wrapper, 'attendees')).toBe('7')
    expect(value(wrapper, 'period-date')).toBe('2026-11-19')
    expect(value(wrapper, 'period-start')).toBe('13:00')
    expect(value(wrapper, 'period-end')).toBe('14:30')
    // 從表單返回時程，不會再看到剛才的對話框
    await find(wrapper, 'reschedule-back').trigger('click')
    expect(find(wrapper, 'modal').exists()).toBe(false)
  })

  it('開改期表單查詢失敗時，在對話框顯示後端的 detail', async () => {
    const wrapper = await dropAndConfirm(overlap)
    get.mockResolvedValue({ error: { detail: '查詢失敗' }, response: { status: 500 } })
    await find(wrapper, 'move-form').trigger('click')
    await flushPromises()
    expect(find(wrapper, 'move-error').text()).toBe('查詢失敗')
    expect(wrapper.find('form').exists()).toBe(false)
  })

  it('開改期表單查詢回來前就關掉對話框，不會跳出表單', async () => {
    const wrapper = await dropAndConfirm(overlap)
    let respond: (value: unknown) => void = () => {}
    get.mockReturnValue(new Promise((resolve) => (respond = resolve)))
    await find(wrapper, 'move-form').trigger('click')
    await find(wrapper, 'move-cancel').trigger('click')
    respond({ data: { items: [mine('b1')] } })
    await flushPromises()
    expect(wrapper.find('form').exists()).toBe(false)
  })
})

describe('會議室時程：狀態畫面', () => {
  it('沒有預約時週格線還在', async () => {
    const wrapper = await mountPage()
    expect(wrapper.find('.fc-timegrid-slot').exists()).toBe(true)
    expect(wrapper.find('.fc-event').exists()).toBe(false)
  })

  it('沒有預約的清單模式顯示這週沒有預約', async () => {
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-20&view=list' })
    expect(wrapper.text()).toContain('這週沒有預約')
  })

  it('換週載入中時週格線還在，清單不會先說沒有預約', async () => {
    const wrapper = await mountPage({ url: '/rooms/r1/schedule?date=2026-11-20&view=list' })
    get.mockImplementation(() => new Promise(() => {}))
    await wrapper.find('[data-testid="next-week"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('.fc').exists()).toBe(true)
    expect(wrapper.find('[data-testid="calendar-status"]').text()).toBe('載入中…')
    expect(wrapper.text()).not.toContain('這週沒有預約')
  })

  it('會議室不存在時顯示後端的 detail', async () => {
    get.mockImplementation(async (path: string) => {
      if (path === '/rooms') return { data: [] }
      if (path === '/booking-rules') return { data: rules }
      return { error: { detail: '找不到會議室 r1' }, response: { status: 404 } }
    })
    const wrapper = await mountPage()
    expect(wrapper.text()).toContain('找不到會議室 r1')
    expect(wrapper.find('.fc').exists()).toBe(false)
  })
})
