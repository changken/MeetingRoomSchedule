import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import RoomScheduleView from './RoomScheduleView.vue'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn(), POST: vi.fn() }, setUnauthorizedHandler: vi.fn() }))

const get = api.GET as unknown as ReturnType<typeof vi.fn>
const post = api.POST as unknown as ReturnType<typeof vi.fn>

async function mountPage(role = 'employee') {
  const pinia = createPinia()
  setActivePinia(pinia)
  const session = useSessionStore()
  session.status = 'employee'
  session.me = { id: 'me', email: 'me@x.y', displayName: 'Me', role }
  const router = createAppRouter(createMemoryHistory())
  await router.push('/rooms/r1/schedule?date=2026-11-20')
  await router.isReady()
  const wrapper = mount(RoomScheduleView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return wrapper
}

const room = { id: 'r1', name: '大會議室', capacity: 12, isActive: true, equipment: [] }

describe('會議室時程', () => {
  beforeEach(() => get.mockReset())

  it('列出當天每一筆預約的主題、預約人和台北時間的時段', async () => {
    get.mockImplementation(async (path: string) =>
      path === '/rooms'
        ? { data: [room] }
        : {
            data: [
              {
                id: 'b1',
                period: { start: '2026-11-20T01:00:00Z', end: '2026-11-20T02:30:00Z' },
                subject: '週會',
                organizer: { id: 'e1', displayName: 'Alice' },
                status: 'confirmed',
              },
            ],
          },
    )
    const wrapper = await mountPage()
    const text = wrapper.text()
    expect(text).toContain('大會議室')
    expect(text).toContain('09:00–10:30')
    expect(text).toContain('週會')
    expect(text).toContain('Alice')
    expect(text).toContain('已預約')
    expect(get).toHaveBeenCalledWith('/rooms/{id}/schedule', {
      params: { path: { id: 'r1' }, query: { from: '2026-11-20', to: '2026-11-21' } },
    })
  })

  it('當天沒有預約時顯示沒有預約的畫面', async () => {
    get.mockImplementation(async (path: string) => (path === '/rooms' ? { data: [room] } : { data: [] }))
    const wrapper = await mountPage()
    expect(wrapper.find('[data-testid="empty"]').text()).toContain('沒有預約')
  })

  it('會議室不存在時顯示後端的 detail', async () => {
    get.mockImplementation(async (path: string) =>
      path === '/rooms' ? { data: [] } : { error: { detail: '找不到會議室 r1' }, response: { status: 404 } },
    )
    const wrapper = await mountPage()
    expect(wrapper.text()).toContain('找不到會議室 r1')
  })
})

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

// 明天的預約，才不會因為「現在」過了報到截止而失去取消按鈕
function item(id: string, organizerId: string, status = 'confirmed', offsetMs = 24 * 3600_000) {
  const start = new Date(Date.now() + offsetMs)
  return {
    id,
    period: { start: start.toISOString(), end: new Date(start.getTime() + 3600_000).toISOString() },
    subject: `會議 ${id}`,
    organizer: { id: organizerId, displayName: organizerId },
    status,
  }
}

function serve(items: unknown[]) {
  get.mockImplementation(async (path: string) => {
    if (path === '/rooms') return { data: [room] }
    if (path === '/booking-rules') return { data: rules }
    return { data: items }
  })
}

describe('會議室時程：管理員取消別人的預約', () => {
  beforeEach(() => {
    get.mockReset()
    post.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
  })

  it('管理員只在別人的有效預約上看到取消按鈕', async () => {
    serve([item('b1', 'other'), item('b2', 'me'), item('b3', 'other', 'checked_in')])
    const wrapper = await mountPage('admin')
    const rows = wrapper.findAll('li')
    expect(rows[0].find('[data-testid="admin-cancel"]').exists()).toBe(true)
    expect(rows[1].find('[data-testid="admin-cancel"]').exists()).toBe(false)
    expect(rows[2].find('[data-testid="admin-cancel"]').exists()).toBe(false)
  })

  it('一般員工看不到別人預約的取消按鈕', async () => {
    serve([item('b1', 'other')])
    const wrapper = await mountPage('employee')
    expect(wrapper.find('[data-testid="admin-cancel"]').exists()).toBe(false)
  })

  it('取消原因必填，填了才能確定，取消後重新載入時程', async () => {
    serve([item('b1', 'other')])
    const wrapper = await mountPage('admin')
    await wrapper.find('[data-testid="admin-cancel"]').trigger('click')
    const confirm = wrapper.find('[data-testid="cancel-confirm"]')
    expect((confirm.element as HTMLButtonElement).disabled).toBe(true)
    await wrapper.find('[data-testid="cancel-reason"]').setValue('會議室要維修')
    expect((confirm.element as HTMLButtonElement).disabled).toBe(false)
    serve([])
    await confirm.trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/bookings/{id}/cancel', {
      params: { path: { id: 'b1' } },
      body: { reason: '會議室要維修' },
    })
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(wrapper.find('[data-testid="empty"]').exists()).toBe(true)
  })

  it('過了報到截止、還沒被釋放的預約，取消按鈕停用且不能送出', async () => {
    // 開始後 20 分鐘，超過報到截止的 15 分鐘
    serve([item('b1', 'other', 'confirmed', -20 * 60_000)])
    const wrapper = await mountPage('admin')
    const button = wrapper.find('[data-testid="admin-cancel"]')
    expect((button.element as HTMLButtonElement).disabled).toBe(true)
    await button.trigger('click')
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(post).not.toHaveBeenCalled()
  })
})
