import { describe, expect, it } from 'vitest'
import { endOptions, isOpenDay, startOptions, type BookingRules } from './slots'

const rules: BookingRules = {
  slotMinutes: 15,
  minDurationMinutes: 15,
  maxDurationMinutes: 240,
  bookingHorizonDays: 30,
  openingTime: '08:00',
  closingTime: '20:00',
  timeZone: 'Asia/Taipei',
  openDays: [1, 2, 3, 4, 5],
  checkInOpensBeforeMinutes: 10,
  checkInDeadlineMinutes: 15,
}

describe('時段選項', () => {
  it('開始時間從開門到關門前一個最短時段，每 15 分鐘一格', () => {
    const options = startOptions(rules)
    expect(options[0]).toBe('08:00')
    expect(options[1]).toBe('08:15')
    expect(options.at(-1)).toBe('19:45')
    expect(options).toHaveLength(48)
  })

  it('結束時間從開始後一個最短時段到最長時段', () => {
    const options = endOptions(rules, '09:00')
    expect(options[0]).toBe('09:15')
    expect(options.at(-1)).toBe('13:00')
  })

  it('結束時間不會晚於關門時間', () => {
    expect(endOptions(rules, '18:30').at(-1)).toBe('20:00')
  })

  it('選項跟著規則的數字走，不寫死', () => {
    const custom = { ...rules, slotMinutes: 30, minDurationMinutes: 30, maxDurationMinutes: 60 }
    expect(endOptions(custom, '09:00')).toEqual(['09:30', '10:00'])
    expect(startOptions(custom)[1]).toBe('08:30')
  })

  it('還沒選開始時間時沒有結束時間的選項', () => {
    expect(endOptions(rules, '')).toEqual([])
  })
})

describe('開放星期', () => {
  it('週一到週五開放，週末不開放', () => {
    expect(isOpenDay(rules, '2026-11-20')).toBe(true) // 星期五
    expect(isOpenDay(rules, '2026-11-21')).toBe(false) // 星期六
    expect(isOpenDay(rules, '2026-11-22')).toBe(false) // 星期日
  })
})
