import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import PeriodPicker from './PeriodPicker.vue'
import type { BookingRules } from '../lib/slots'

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

// 台北 2026-11-20 10:00（星期五）
const now = new Date('2026-11-20T02:00:00Z')

function mountPicker(date: string) {
  return mount(PeriodPicker, { props: { rules, now, modelValue: { date, start: '', end: '' } } })
}

describe('時段輸入', () => {
  it('日期只能選今天到預約期限之間', () => {
    const input = mountPicker('2026-11-20').find('[data-testid="period-date"]')
    expect(input.attributes('min')).toBe('2026-11-20')
    expect(input.attributes('max')).toBe('2026-12-20')
  })

  it('選今天時，已經過去的開始時間不能選', () => {
    const options = mountPicker('2026-11-20').findAll('[data-testid="period-start"] option')
    const disabled = (t: string) => options.find((o) => o.text() === t)?.attributes('disabled') !== undefined
    expect(disabled('09:45')).toBe(true)
    expect(disabled('10:00')).toBe(true)
    expect(disabled('10:15')).toBe(false)
  })

  it('選之後的日期，所有開始時間都能選', () => {
    const options = mountPicker('2026-11-23').findAll('[data-testid="period-start"] option')
    expect(options.some((o) => o.attributes('disabled') !== undefined && o.text() !== '選擇')).toBe(false)
  })
})
