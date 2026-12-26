import type { components } from '../api/schema'
import { utcToTaipeiDate, weekdayOf } from './taipei'

type RulesResponse = components['schemas']['GetBookingRulesResponse']

// API 的整數型別在 OpenAPI 是 number | string，進來時一次轉成 number
export interface BookingRules {
  slotMinutes: number
  minDurationMinutes: number
  maxDurationMinutes: number
  bookingHorizonDays: number
  openingTime: string
  closingTime: string
  timeZone: string
  openDays: number[]
  checkInOpensBeforeMinutes: number
  checkInDeadlineMinutes: number
}

export function toRules(r: RulesResponse): BookingRules {
  return {
    slotMinutes: Number(r.slotMinutes),
    minDurationMinutes: Number(r.minDurationMinutes),
    maxDurationMinutes: Number(r.maxDurationMinutes),
    bookingHorizonDays: Number(r.bookingHorizonDays),
    openingTime: r.openingTime,
    closingTime: r.closingTime,
    timeZone: r.timeZone,
    openDays: r.openDays.map(Number),
    checkInOpensBeforeMinutes: Number(r.checkInOpensBeforeMinutes),
    checkInDeadlineMinutes: Number(r.checkInDeadlineMinutes),
  }
}

function toMinutes(time: string): number {
  const [h, m] = time.split(':').map(Number)
  return h * 60 + m
}

function toTime(minutes: number): string {
  const h = String(Math.floor(minutes / 60)).padStart(2, '0')
  const m = String(minutes % 60).padStart(2, '0')
  return `${h}:${m}`
}

function range(from: number, to: number, step: number): string[] {
  const out: string[] = []
  for (let t = from; t <= to; t += step) out.push(toTime(t))
  return out
}

/** 開始時間的選項：對齊時間格，且至少留得下最短時段。 */
export function startOptions(rules: BookingRules): string[] {
  return range(
    toMinutes(rules.openingTime),
    toMinutes(rules.closingTime) - rules.minDurationMinutes,
    rules.slotMinutes,
  )
}

/** 結束時間的選項：開始後至少最短時段、至多最長時段，且不晚於關門時間。 */
export function endOptions(rules: BookingRules, start: string): string[] {
  if (!start) return []
  const from = toMinutes(start) + rules.minDurationMinutes
  const to = Math.min(toMinutes(start) + rules.maxDurationMinutes, toMinutes(rules.closingTime))
  return range(from, to, rules.slotMinutes)
}

/** 預約期限內最後一個可以選的台北日期（含整天），建立預約的日期上限和週檢視的拖拉共用。 */
export function lastBookableDate(rules: BookingRules, now: Date): string {
  return utcToTaipeiDate(new Date(now.getTime() + rules.bookingHorizonDays * 86_400_000))
}

/** 這一天（台北日期）是不是開放的星期。 */
export function isOpenDay(rules: BookingRules, date: string): boolean {
  return rules.openDays.includes(weekdayOf(date))
}
