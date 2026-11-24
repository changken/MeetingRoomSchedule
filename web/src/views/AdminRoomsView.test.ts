import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import AdminRoomsView from './AdminRoomsView.vue'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({
  api: { GET: vi.fn(), POST: vi.fn(), PUT: vi.fn() },
  setUnauthorizedHandler: vi.fn(),
}))

const get = api.GET as unknown as ReturnType<typeof vi.fn>
const post = api.POST as unknown as ReturnType<typeof vi.fn>
const put = api.PUT as unknown as ReturnType<typeof vi.fn>

const rooms = [
  { id: 'r1', name: '大會議室', capacity: 12, isActive: true, equipment: [{ code: 'projector', name: '投影機' }] },
  { id: 'r2', name: '舊會議室', capacity: 4, isActive: false, equipment: [] },
]
const equipment = [
  { id: 'e1', code: 'projector', name: '投影機' },
  { id: 'e2', code: 'whiteboard', name: '白板' },
]

async function mountPage() {
  const pinia = createPinia()
  setActivePinia(pinia)
  const session = useSessionStore()
  session.status = 'employee'
  session.me = { id: 'a1', email: 'admin@x.y', displayName: 'Admin', role: 'admin' }
  const router = createAppRouter(createMemoryHistory())
  await router.push('/admin/rooms')
  await router.isReady()
  const wrapper = mount(AdminRoomsView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return wrapper
}

describe('會議室維護頁', () => {
  beforeEach(() => {
    get.mockReset().mockImplementation(async (path: string) => ({ data: path === '/rooms' ? rooms : equipment }))
    post.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
    put.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
  })

  it('列表看得到停用的會議室，並標示已停用', async () => {
    const wrapper = await mountPage()
    const rows = wrapper.findAll('[data-testid="room"]')
    expect(rows).toHaveLength(2)
    expect(rows[1].find('[data-testid="inactive"]').text()).toBe('已停用')
    expect(rows[1].find('[data-testid="toggle-active"]').text()).toBe('啟用')
    expect(rows[0].find('[data-testid="toggle-active"]').text()).toBe('停用')
  })

  it('建立會議室會送出名稱和容量並重新載入列表', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="create-room"]').trigger('click')
    await wrapper.find('[data-testid="room-name"]').setValue('新會議室')
    await wrapper.find('[data-testid="room-capacity"]').setValue('6')
    await wrapper.find('[data-testid="form-submit"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/rooms', { body: { name: '新會議室', capacity: 6 } })
    expect(wrapper.find('[data-testid="modal"]').exists()).toBe(false)
    expect(get.mock.calls.filter(([p]) => p === '/rooms')).toHaveLength(2)
  })

  it('修改會議室送出新的名稱和容量', async () => {
    const wrapper = await mountPage()
    await wrapper.findAll('[data-testid="edit"]')[0].trigger('click')
    await wrapper.find('[data-testid="room-capacity"]').setValue('20')
    await wrapper.find('[data-testid="form-submit"]').trigger('click')
    await flushPromises()
    expect(put).toHaveBeenCalledWith('/rooms/{id}', {
      params: { path: { id: 'r1' } },
      body: { name: '大會議室', capacity: 20 },
    })
  })

  it('建立被擋下時在對話框顯示後端的 detail', async () => {
    post.mockResolvedValue({ error: { detail: '名稱已存在' }, response: { ok: false, status: 409 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="create-room"]').trigger('click')
    await wrapper.find('[data-testid="room-capacity"]').setValue('6')
    await wrapper.find('[data-testid="form-submit"]').trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-testid="form-error"]').text()).toBe('名稱已存在')
  })

  it('設定設備送出勾選的設備代碼', async () => {
    const wrapper = await mountPage()
    await wrapper.findAll('[data-testid="equipment"]')[0].trigger('click')
    const options = wrapper.findAll('[data-testid="equipment-option"]')
    expect((options[0].element as HTMLInputElement).checked).toBe(true)
    await options[1].setValue(true)
    await wrapper.find('[data-testid="equipment-submit"]').trigger('click')
    await flushPromises()
    expect(put).toHaveBeenCalledWith('/rooms/{id}/equipment', {
      params: { path: { id: 'r1' } },
      body: { codes: ['projector', 'whiteboard'] },
    })
  })

  it('停用有有效預約的會議室時顯示後端的拒絕訊息', async () => {
    post.mockResolvedValue({ error: { detail: '會議室還有有效預約，無法停用' }, response: { ok: false, status: 422 } })
    const wrapper = await mountPage()
    await wrapper.findAll('[data-testid="toggle-active"]')[0].trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/rooms/{id}/deactivate', { params: { path: { id: 'r1' } } })
    expect(wrapper.find('[data-testid="action-error"]').text()).toBe('會議室還有有效預約，無法停用')
  })

  it('停用的會議室可以重新啟用', async () => {
    const wrapper = await mountPage()
    await wrapper.findAll('[data-testid="toggle-active"]')[1].trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/rooms/{id}/activate', { params: { path: { id: 'r2' } } })
  })

  it('容量留空時不能送出', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="create-room"]').trigger('click')
    await wrapper.find('[data-testid="room-name"]').setValue('新會議室')
    expect((wrapper.find('[data-testid="form-submit"]').element as HTMLButtonElement).disabled).toBe(true)
    await wrapper.find('[data-testid="form-submit"]').trigger('click')
    expect(post).not.toHaveBeenCalled()
  })
})
