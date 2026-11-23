import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api } from '../api/client'
import { unwrap } from '../api/unwrap'
import { toRules, type BookingRules } from '../lib/slots'

// 規則參數來自後端，整個 session 只載入一次
export const useRulesStore = defineStore('rules', () => {
  const rules = ref<BookingRules | null>(null)

  // 載入中的 promise：同時呼叫共用同一次請求，失敗時清掉才能重試
  let pending: Promise<BookingRules> | null = null

  function load(): Promise<BookingRules> {
    if (rules.value) return Promise.resolve(rules.value)
    pending ??= unwrap(api.GET('/booking-rules'))
      .then((r) => (rules.value = toRules(r)))
      .finally(() => {
        pending = null
      })
    return pending
  }

  return { rules, load }
})
