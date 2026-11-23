import { describe, expect, it } from 'vitest'
import { canCancel, canCheckIn, canReschedule } from './bookingActions'
import type { BookingRules } from './slots'

const rules = { checkInOpensBeforeMinutes: 10, checkInDeadlineMinutes: 15 } as BookingRules
const start = '2026-11-20T01:00:00Z'
const at = (min: number) => new Date(new Date(start).getTime() + min * 60_000)
const confirmed = { status: 'confirmed', start }

describe('報到按鈕', () => {
  it('開始前 10 分鐘（含）才出現', () => {
    expect(canCheckIn(confirmed, rules, at(-11))).toBe(false)
    expect(canCheckIn(confirmed, rules, at(-10))).toBe(true)
  })
  it('開始後 15 分鐘（不含）之前都還在', () => {
    expect(canCheckIn(confirmed, rules, at(14))).toBe(true)
    expect(canCheckIn(confirmed, rules, at(15))).toBe(false)
  })
  it('已報到、已取消、已釋放都看不到', () => {
    for (const status of ['checked_in', 'cancelled', 'released']) {
      expect(canCheckIn({ status, start }, rules, at(0))).toBe(false)
    }
  })
  it('時窗用規則端點的數字，不寫死', () => {
    const custom = { checkInOpensBeforeMinutes: 5, checkInDeadlineMinutes: 30 } as BookingRules
    expect(canCheckIn(confirmed, custom, at(-6))).toBe(false)
    expect(canCheckIn(confirmed, custom, at(-5))).toBe(true)
    expect(canCheckIn(confirmed, custom, at(29))).toBe(true)
    expect(canCheckIn(confirmed, custom, at(30))).toBe(false)
  })
})

describe('取消按鈕', () => {
  it('開始前任何時間都可以', () => {
    expect(canCancel(confirmed, rules, at(-60 * 24 * 7))).toBe(true)
  })
  it('開始後 15 分鐘（不含）之前可以，到了就不行', () => {
    expect(canCancel(confirmed, rules, at(14))).toBe(true)
    expect(canCancel(confirmed, rules, at(15))).toBe(false)
  })
  it('已報到、已取消、已釋放都看不到', () => {
    for (const status of ['checked_in', 'cancelled', 'released']) {
      expect(canCancel({ status, start }, rules, at(-30))).toBe(false)
    }
  })
})

describe('改期按鈕', () => {
  it('開始之前可以，剛好開始就不行', () => {
    expect(canReschedule(confirmed, at(-1))).toBe(true)
    expect(canReschedule(confirmed, at(0))).toBe(false)
  })
  it('已報到、已取消、已釋放都看不到', () => {
    for (const status of ['checked_in', 'cancelled', 'released']) {
      expect(canReschedule({ status, start }, at(-30))).toBe(false)
    }
  })
})
