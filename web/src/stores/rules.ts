import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api } from '../api/client'
import { unwrap } from '../api/unwrap'
import { toRules, type BookingRules } from '../lib/slots'

// 規則參數來自後端，整個 session 只載入一次
export const useRulesStore = defineStore('rules', () => {
  const rules = ref<BookingRules | null>(null)

  async function load(): Promise<BookingRules> {
    if (!rules.value) {
      rules.value = toRules(await unwrap(api.GET('/booking-rules')))
    }
    return rules.value
  }

  return { rules, load }
})
