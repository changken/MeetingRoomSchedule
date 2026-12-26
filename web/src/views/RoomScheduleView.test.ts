import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import FullCalendar from '@fullcalendar/vue3'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import RoomScheduleView from './RoomScheduleView.vue'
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
