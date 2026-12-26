import type { CalendarOptions, EventInput } from '@fullcalendar/core'
import { endOptions, isOpenDay, startOptions, type BookingRules } from './slots'
import { addDays, utcToTaipeiDate, utcToTaipeiTime, weekdayOf } from './taipei'

/** 包含這一天的那一週：週一到下週一，半開區間，可以直接當 API 的 from／to。 */
export function weekRange(date: string): { from: string; to: string } {
  const from = addDays(date, -((weekdayOf(date) + 6) % 7))
  return { from, to: addDays(from, 7) }
}

/** 預約規則轉成 FullCalendar 的設定。slotDuration 傳純數字會被當成毫秒，所以要帶單位。 */
export function calendarSettings(rules: BookingRules): CalendarOptions {
  return {
    firstDay: 1,
    timeZone: rules.timeZone,
    slotMinTime: rules.openingTime,
    slotMaxTime: rules.closingTime,
    slotDuration: { minutes: rules.slotMinutes },
    hiddenDays: [0, 1, 2, 3, 4, 5, 6].filter((day) => !rules.openDays.includes(day)),
    nowIndicator: true,
  }
}

/**
 * 拖拉選到的範圍能不能帶到建立預約：同一天、開放時間內、對齊時間格、起點不早於現在、長度在規則內。
 * 直接用建立預約表單的選項判斷，帶過去的值才不會被表單丟掉。這只是帶值輔助，最後由後端判斷。
 */
export function canSelect(start: Date, end: Date, now: Date, rules: BookingRules): boolean {
  const date = utcToTaipeiDate(start)
  const from = utcToTaipeiTime(start)
  return (
    utcToTaipeiDate(end) === date &&
    start >= now &&
    isOpenDay(rules, date) &&
    startOptions(rules).includes(from) &&
    endOptions(rules, from).includes(utcToTaipeiTime(end))
  )
}

// 狀態的中文和配色，會議室時程和我的預約共用。
// 配色走事件的顏色屬性（inline style），不覆寫 FullCalendar 的 CSS；danger 只留給破壞性按鈕。
const solid = (color: string) => ({ backgroundColor: color, borderColor: color, textColor: '#fff' })
const subtle = (theme: string) => ({
  backgroundColor: `var(--bs-${theme}-bg-subtle)`,
  borderColor: `var(--bs-${theme}-border-subtle)`,
  textColor: `var(--bs-${theme}-text-emphasis)`,
})

const statuses: Record<string, { label: string; colors: ReturnType<typeof subtle>; struck?: boolean }> = {
  confirmed: { label: '已預約', colors: solid('var(--bs-primary)') },
  checked_in: { label: '已報到', colors: solid('var(--bs-success)') },
  cancelled: { label: '已取消', colors: subtle('secondary'), struck: true },
  released: { label: '已釋放', colors: subtle('warning'), struck: true },
}

export function statusLabel(status: string): string {
  return statuses[status]?.label ?? status
}

// start、end 是 API 的 UTC ISO 字串；兩個查詢端點的欄位形狀不同，由畫面自己攤平成這個樣子
export interface CalendarBooking {
  id: string
  subject: string
  status: string
  start: string
  end: string
  mine?: boolean
}

export function bookingEvent({ id, subject, status, start, end, mine }: CalendarBooking): EventInput {
  const style = statuses[status] ?? statuses.confirmed
  return {
    id,
    // 「我的」放在標題裡，週格線和清單兩種檢視都看得到
    title: mine ? `我的・${subject}` : subject,
    start,
    end,
    ...style.colors,
    classNames: [
      ...(style.struck ? ['text-decoration-line-through'] : []),
      ...(mine ? ['border', 'border-3', 'border-dark'] : []),
    ],
  }
}
