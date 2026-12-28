import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { currentTime } from '../lib/clock'
import { isRealDate } from '../lib/searchQuery'
import { utcToTaipeiDate } from '../lib/taipei'

export type CalendarMode = 'week' | 'list'

// 週檢視畫面的網址狀態：date 決定看包含哪一天的那一週，view 是週檢視或清單。
// 網址是唯一來源，重新整理或分享連結都會回到同一週、同一模式。
export function useCalendarQuery() {
  const route = useRoute()
  const router = useRouter()
  const ownRoute = route.name
  // 離開這一頁時網址已經是別頁的：維持原值，也不要改寫別頁的網址
  const active = () => route.name === ownRoute
  // 在這一頁時跟著網址，離開後停在最後的值。setup 時一定在這一頁，所以先讀一次
  function whileActive<T>(read: () => T) {
    let last = read()
    return computed<T>(() => {
      if (active()) last = read()
      return last
    })
  }

  const today = () => utcToTaipeiDate(currentTime())
  // 窄於 Bootstrap 的 md（768px）預設清單
  const defaultMode: CalendarMode = window.innerWidth < 768 ? 'list' : 'week'

  const date = whileActive(() => {
    const value = route.query.date
    return typeof value === 'string' && isRealDate(value) ? value : today()
  })
  const mode = whileActive<CalendarMode>(() => {
    const value = route.query.view
    return value === 'week' || value === 'list' ? value : defaultMode
  })

  // 畫面自己的其他網址參數；沒帶是 undefined
  function param(name: string) {
    return whileActive(() => {
      const value = route.query[name]
      return typeof value === 'string' ? value : undefined
    })
  }

  // 值給 undefined 代表移除那個參數
  function setQuery(patch: Record<string, string | undefined>) {
    void router.replace({ query: { ...route.query, ...patch } })
  }

  // 缺少或不合法的值用預設值補回網址；兩個參數一次寫入，分兩次會互相蓋掉
  watch(
    () => route.query,
    () => {
      if (active() && (route.query.date !== date.value || route.query.view !== mode.value)) {
        setQuery({ date: date.value, view: mode.value })
      }
    },
    { immediate: true },
  )

  return { date, mode, param, setQuery, whileActive }
}
