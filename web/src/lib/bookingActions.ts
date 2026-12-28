import type { BookingRules } from './slots'

// 我的預約每筆能做哪些動作：由狀態、開始時間和規則端點的時窗數字決定。
// 這只是決定要不要顯示按鈕，被擋下時的最後裁判仍是後端。
interface ActionTarget {
  status: string
  start: string
}

const MINUTE = 60_000
const startMs = (b: ActionTarget) => new Date(b.start).getTime()
const isConfirmed = (b: ActionTarget) => b.status === 'confirmed'

/** 狀態是已預約，且在開始前 N 分鐘（含）到開始後 M 分鐘（不含）之間。 */
export function canCheckIn(b: ActionTarget, rules: BookingRules, now: Date): boolean {
  const t = now.getTime()
  return (
    isConfirmed(b) &&
    t >= startMs(b) - rules.checkInOpensBeforeMinutes * MINUTE &&
    t < startMs(b) + rules.checkInDeadlineMinutes * MINUTE
  )
}

/** 狀態是已預約，且在開始後 M 分鐘（不含）之前。 */
export function canCancel(b: ActionTarget, rules: BookingRules, now: Date): boolean {
  return isConfirmed(b) && now.getTime() < startMs(b) + rules.checkInDeadlineMinutes * MINUTE
}

/** 狀態是已預約，且還沒開始。 */
export function canReschedule(b: ActionTarget, now: Date): boolean {
  return isConfirmed(b) && now.getTime() < startMs(b)
}

export interface ActionAvailability {
  checkIn: boolean
  reschedule: boolean
  cancel: boolean
}

export function availableActions(b: ActionTarget, rules: BookingRules, now: Date): ActionAvailability {
  return { checkIn: canCheckIn(b, rules, now), reschedule: canReschedule(b, now), cancel: canCancel(b, rules, now) }
}
