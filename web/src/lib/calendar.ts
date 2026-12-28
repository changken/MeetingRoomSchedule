import type { CalendarOptions, EventInput } from '@fullcalendar/core'
import { statusInfo } from './bookingStatus'
import { endOptions, isOpenDay, lastBookableDate, startOptions, type BookingRules } from './slots'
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
 * 拖拉選到的範圍能不能帶到建立預約，也決定既有 Booking 能拖到哪裡：同一天、開放時間內、對齊時間格、起點不早於現在、不超過預約期限、長度在規則內。
 * 直接用建立預約表單的選項判斷，帶過去的值才不會被表單丟掉。這只是帶值輔助，最後由後端判斷。
 */
export function canSelect(start: Date, end: Date, now: Date, rules: BookingRules): boolean {
  const date = utcToTaipeiDate(start)
  const from = utcToTaipeiTime(start)
  return (
    utcToTaipeiDate(end) === date &&
    start >= now &&
    date <= lastBookableDate(rules, now) &&
    isOpenDay(rules, date) &&
    startOptions(rules).includes(from) &&
    endOptions(rules, from).includes(utcToTaipeiTime(end))
  )
}

// start、end 是 API 的 UTC ISO 字串；兩個查詢端點的欄位形狀不同，由畫面自己攤平成這個樣子
export interface CalendarBooking {
  id: string
  subject: string
  // 跨會議室的畫面才給，標題會帶上會議室名稱
  roomName?: string
  status: string
  start: string
  end: string
  mine?: boolean
  // 能不能在週檢視拖移、拉上下緣改期
  draggable?: boolean
}

export function bookingEvent({ id, subject, roomName, status, start, end, mine, draggable }: CalendarBooking): EventInput {
  const { colors, active } = statusInfo(status)
  const title = roomName ? `${roomName}・${subject}` : subject
  return {
    id,
    // 「我的」放在標題裡，週格線和清單兩種檢視都看得到
    title: mine ? `我的・${title}` : title,
    start,
    end,
    editable: !!draggable,
    ...colors,
    classNames: [
      ...(active ? [] : ['text-decoration-line-through']),
      ...(mine ? ['border', 'border-3', 'border-dark'] : []),
    ],
  }
}
