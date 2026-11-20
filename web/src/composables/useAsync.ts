import { ref } from 'vue'
import { ApiError } from '../api/unwrap'

// 包住一次非同步載入：載入中、錯誤訊息（含是否為網路失敗）、重試
export function useAsync<T>(load: () => Promise<T>) {
  const data = ref<T | null>(null)
  const loading = ref(false)
  const error = ref<string | null>(null)
  const network = ref(false)

  async function run() {
    loading.value = true
    error.value = null
    network.value = false
    try {
      data.value = await load()
    } catch (e) {
      data.value = null
      error.value = e instanceof Error ? e.message : '發生未知錯誤'
      network.value = e instanceof ApiError && e.network
    } finally {
      loading.value = false
    }
  }

  return { data, loading, error, network, run }
}
