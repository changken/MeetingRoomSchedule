import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { supabase } from '../lib/supabase'

export type Me = components['schemas']['GetMeResponse']

// unknown：還沒檢查過；denied：有 Account 但不是 Employee（GET /me 回 403）
export type SessionStatus = 'unknown' | 'anonymous' | 'employee' | 'denied' | 'error'

export const useSessionStore = defineStore('session', () => {
  const status = ref<SessionStatus>('unknown')
  const me = ref<Me | null>(null)
  const error = ref<string | null>(null)

  async function loadMe() {
    me.value = null
    try {
      const { response, data } = await api.GET('/me')
      if (response.status === 200 && data) {
        me.value = data
        status.value = 'employee'
      } else if (response.status === 403) {
        status.value = 'denied'
      } else if (response.status === 401) {
        // token 無效：登出，讓使用者重新登入
        await supabase.auth.signOut()
        status.value = 'anonymous'
      } else {
        status.value = 'error'
        error.value = '無法取得帳號資訊，請稍後再試'
      }
    } catch {
      status.value = 'error'
      error.value = '無法連線到伺服器，請稍後再試'
    }
  }

  // 重新整理後從 supabase-js 保存的 session 還原登入狀態
  async function init() {
    const { data } = await supabase.auth.getSession()
    if (!data.session) {
      status.value = 'anonymous'
      return
    }
    await loadMe()
  }

  async function signIn(email: string, password: string) {
    error.value = null
    const { error: authError } = await supabase.auth.signInWithPassword({ email, password })
    if (authError) {
      status.value = 'anonymous'
      error.value =
        authError.code === 'invalid_credentials' ? '帳號或密碼不正確' : '登入失敗，請稍後再試'
      return
    }
    await loadMe()
  }

  async function signOut() {
    try {
      await supabase.auth.signOut()
    } finally {
      // 呼叫失敗也要清掉本機狀態，否則路由守衛會把人從登入頁彈回主畫面
      me.value = null
      error.value = null
      status.value = 'anonymous'
    }
  }

  return { status, me, error, init, signIn, signOut }
})
