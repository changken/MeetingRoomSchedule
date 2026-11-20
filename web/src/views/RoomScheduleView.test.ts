import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import RoomScheduleView from './RoomScheduleView.vue'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({ api: { GET: vi.fn() }, setUnauthorizedHandler: vi.fn() }))

const get = api.GET as unknown as ReturnType<typeof vi.fn>

async function mountPage() {
  const pinia = createPinia()
  setActivePinia(pinia)
  useSessionStore().status = 'employee'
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
      params: { path: { id: 'r1' }, query: { date: '2026-11-20' } },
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
