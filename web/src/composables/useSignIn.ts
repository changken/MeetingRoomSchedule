import { useRouter } from 'vue-router'
import { landingFor } from '../router'
import { useSessionStore } from '../stores/session'

// 登入後依結果進主畫面或拒絕頁；失敗時留在原頁，錯誤訊息在 store.error
export function useSignIn() {
  const session = useSessionStore()
  const router = useRouter()

  return async function signIn(email: string, password: string) {
    await session.signIn(email, password)
    await router.replace({ name: landingFor(session.status) })
  }
}
