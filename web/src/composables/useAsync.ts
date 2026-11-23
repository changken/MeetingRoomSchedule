import { ref } from 'vue'
import { ApiError } from '../api/unwrap'

// 包住一次非同步載入：載入中、錯誤訊息（含是否為網路失敗）、重試
export function useAsync<T>(load: () => Promise<T>) {
  const data = ref<T | null>(null)
  const loading = ref(false)
  const error = ref<string | null>(null)
  const network = ref(false)

  // 請求序號：只接受最新一次呼叫的結果，避免舊回應蓋掉新資料
  let runId = 0

  async function run() {
    const current = ++runId
    const stale = () => current !== runId
    loading.value = true
    error.value = null
    network.value = false
    try {
      const result = await load()
      if (stale()) return
      data.value = result
    } catch (e) {
      if (stale()) return
      data.value = null
      error.value = e instanceof Error ? e.message : '發生未知錯誤'
      network.value = e instanceof ApiError && e.network
    } finally {
      if (!stale()) loading.value = false
    }
  }

  return { data, loading, error, network, run }
}
