import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { api } from '../api/client'
import { createAppRouter } from '../router'
import { useSessionStore } from '../stores/session'
import AdminEquipmentView from './AdminEquipmentView.vue'

vi.mock('../lib/supabase', () => ({ supabase: { auth: {} } }))
vi.mock('../api/client', () => ({
  api: { GET: vi.fn(), POST: vi.fn(), PUT: vi.fn(), DELETE: vi.fn() },
  setUnauthorizedHandler: vi.fn(),
}))

const get = api.GET as unknown as ReturnType<typeof vi.fn>
const post = api.POST as unknown as ReturnType<typeof vi.fn>
const put = api.PUT as unknown as ReturnType<typeof vi.fn>
const del = api.DELETE as unknown as ReturnType<typeof vi.fn>

async function mountPage() {
  const pinia = createPinia()
  setActivePinia(pinia)
  const session = useSessionStore()
  session.status = 'employee'
  session.me = { id: 'a1', email: 'admin@x.y', displayName: 'Admin', role: 'admin' }
  const router = createAppRouter(createMemoryHistory())
  await router.push('/admin/equipment')
  await router.isReady()
  const wrapper = mount(AdminEquipmentView, { global: { plugins: [pinia, router] } })
  await flushPromises()
  return wrapper
}

describe('設備維護頁', () => {
  beforeEach(() => {
    get.mockReset().mockResolvedValue({ data: [{ id: 'e1', code: 'projector', name: '投影機' }] })
    post.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
    put.mockReset().mockResolvedValue({ response: { ok: true, status: 200 } })
    del.mockReset().mockResolvedValue({ response: { ok: true, status: 204 } })
  })

  it('列出設備的名稱和代碼', async () => {
    const wrapper = await mountPage()
    expect(wrapper.find('[data-testid="equipment"]').text()).toContain('投影機')
    expect(wrapper.find('[data-testid="equipment"]').text()).toContain('projector')
  })

  it('建立設備送出代碼和名稱', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="create-equipment"]').trigger('click')
    await wrapper.find('[data-testid="equipment-code"]').setValue('whiteboard')
    await wrapper.find('[data-testid="equipment-name"]').setValue('白板')
    await wrapper.find('[data-testid="form-submit"]').trigger('click')
    await flushPromises()
    expect(post).toHaveBeenCalledWith('/equipment', { body: { code: 'whiteboard', name: '白板' } })
  })

  it('修改設備只送名稱，代碼不能改', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="edit"]').trigger('click')
    expect((wrapper.find('[data-testid="equipment-code"]').element as HTMLInputElement).disabled).toBe(true)
    await wrapper.find('[data-testid="equipment-name"]').setValue('高亮投影機')
    await wrapper.find('[data-testid="form-submit"]').trigger('click')
    await flushPromises()
    expect(put).toHaveBeenCalledWith('/equipment/{id}', { params: { path: { id: 'e1' } }, body: { name: '高亮投影機' } })
  })

  it('刪除還有會議室在用的設備時顯示後端的拒絕訊息', async () => {
    del.mockResolvedValue({ error: { detail: '設備還有會議室在使用' }, response: { ok: false, status: 409 } })
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="delete"]').trigger('click')
    await wrapper.find('[data-testid="delete-confirm"]').trigger('click')
    await flushPromises()
    expect(del).toHaveBeenCalledWith('/equipment/{id}', { params: { path: { id: 'e1' } } })
    expect(wrapper.find('[data-testid="action-error"]').text()).toBe('設備還有會議室在使用')
  })

  it('刪除前要先確認，按不刪除就不會呼叫後端', async () => {
    const wrapper = await mountPage()
    await wrapper.find('[data-testid="delete"]').trigger('click')
    expect(wrapper.find('[data-testid="modal"]').text()).toContain('投影機')
    await wrapper.find('[data-testid="modal-close"]').trigger('click')
    expect(del).not.toHaveBeenCalled()
  })
})
