import createClient from 'openapi-fetch'
import type { paths } from './schema'
import { supabase } from '../lib/supabase'

// .env 的網址可能帶結尾斜線，去掉避免變成 //me
const baseUrl = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '')

export const api = createClient<paths>({ baseUrl })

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
})
