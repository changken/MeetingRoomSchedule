import createClient from 'openapi-fetch'
import type { paths } from './schema'
import { supabase } from '../lib/supabase'

// .env 的網址可能帶結尾斜線，去掉避免變成 //me
const baseUrl = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '')

export const api = createClient<paths>({ baseUrl })

// 任何 API 回 401 都會呼叫這個處理函式（清登入狀態、回登入頁）。
// 由 main.ts 註冊，避免 client 反過來依賴 store 和 router
let onUnauthorized: () => void = () => {}
export function setUnauthorizedHandler(handler: () => void) {
  onUnauthorized = handler
}

// 每次請求都帶 supabase-js 目前的 access token（它會自動 refresh）
api.use({
  async onRequest({ request }) {
    const { data } = await supabase.auth.getSession()
    const token = data.session?.access_token
    if (token) {
      request.headers.set('Authorization', `Bearer ${token}`)
    }
    return request
  },
  onResponse({ response }) {
    if (response.status === 401) onUnauthorized()
  },
})
