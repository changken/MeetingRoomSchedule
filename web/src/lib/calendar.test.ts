import { describe, expect, it } from 'vitest'
import { statusLabel } from './bookingStatus'
import { bookingEvent, calendarSettings, canSelect, weekRange } from './calendar'
import { rules } from '../test/rules'

describe('週的起訖（週一到下週一，半開）', () => {
  it('週中的日期取包含它的那一週', () => {
    expect(weekRange('2026-11-20')).toEqual({ from: '2026-11-16', to: '2026-11-23' })
  })

  it('週一就是那一週的起點，週日仍屬於前一個週一開始的那週', () => {
    expect(weekRange('2026-11-16')).toEqual({ from: '2026-11-16', to: '2026-11-23' })
    expect(weekRange('2026-11-22')).toEqual({ from: '2026-11-16', to: '2026-11-23' })
  })

  it('包含 11/1 的那一週跨月', () => {
    expect(weekRange('2026-11-01')).toEqual({ from: '2026-10-26', to: '2026-11-02' })
  })

  it('跨年的週', () => {
    expect(weekRange('2027-01-01')).toEqual({ from: '2026-12-28', to: '2027-01-04' })
  })
})

describe('預約規則轉成行事曆設定', () => {
  it('時間軸、隱藏日、格線長度和時區都來自規則，週一開始並顯示現在時間線', () => {
    expect(calendarSettings(rules)).toEqual({
      firstDay: 1,
      timeZone: 'Asia/Taipei',
      slotMinTime: '08:00',
      slotMaxTime: '20:00',
      slotDuration: { minutes: 15 },
      hiddenDays: [0, 6],
      nowIndicator: true,
    })
  })

  it('規則改了設定跟著改，不寫死', () => {
    const settings = calendarSettings({
      ...rules,
      slotMinutes: 30,
      openingTime: '09:00',
      closingTime: '18:00',
      timeZone: 'Asia/Tokyo',
      openDays: [0, 1, 2, 3, 4, 5, 6],
    })
    expect(settings).toMatchObject({
      timeZone: 'Asia/Tokyo',
      slotMinTime: '09:00',
      slotMaxTime: '18:00',
      slotDuration: { minutes: 30 },
      hiddenDays: [],
    })
  })
})

describe('拖拉選取能不能帶到建立預約', () => {
  // 台北時間 2026-11-20（週五）的牆上時間
  const at = (time: string, date = '2026-11-20') => new Date(`${date}T${time}:00+08:00`)
  const now = at('09:00')
  const can = (start: Date, end: Date) => canSelect(start, end, now, rules)

  it('同一天、開放時間內、晚於現在、長度合法的時段可以選', () => {
    expect(can(at('10:00'), at('11:00'))).toBe(true)
  })

  it('跨日不行', () => {
    expect(can(at('19:00'), at('09:00', '2026-11-23'))).toBe(false)
  })

  it('起點早於現在不行，剛好是現在可以', () => {
    expect(can(at('08:45'), at('09:30'))).toBe(false)
    expect(can(at('09:00'), at('09:30'))).toBe(true)
  })

  it('剛好最長時段可以，超過一格就不行', () => {
    expect(can(at('10:00'), at('14:00'))).toBe(true)
    expect(can(at('10:00'), at('14:15'))).toBe(false)
  })

  it('開放時間外不行，貼著開門和關門時間可以', () => {
    const early = at('07:00')
    expect(canSelect(at('08:00'), at('09:00'), early, rules)).toBe(true)
    expect(canSelect(at('07:45'), at('09:00'), early, rules)).toBe(false)
    expect(can(at('19:00'), at('20:00'))).toBe(true)
    expect(can(at('19:30'), at('20:15'))).toBe(false)
  })

  it('超過預約期限不行，期限當天整天都可以（和建立預約的日期上限一致）', () => {
    // 2026-11-17（週二）起 30 天是 12/17（週四）
    const today = at('09:00', '2026-11-17')
    const on = (date: string) => canSelect(at('19:00', date), at('20:00', date), today, rules)
    expect(on('2026-12-17')).toBe(true)
    expect(on('2026-12-18')).toBe(false)
  })

  it('不開放的星期不行', () => {
    expect(can(at('10:00', '2026-11-21'), at('11:00', '2026-11-21'))).toBe(false)
  })

  it('沒對齊時間格不行', () => {
    expect(can(at('10:05'), at('11:00'))).toBe(false)
    expect(can(at('10:00'), at('10:50'))).toBe(false)
  })
})

describe('Booking 轉成行事曆事件', () => {
  const booking = {
    id: 'b1',
    subject: '週會',
    status: 'confirmed',
    start: '2026-11-20T01:00:00Z',
    end: '2026-11-20T02:00:00Z',
  }

  it('帶上主題和 API 原本的時間字串', () => {
    expect(bookingEvent(booking)).toMatchObject({ id: 'b1', title: '週會', start: booking.start, end: booking.end })
  })

  it.each([
    ['confirmed', '已預約', 'var(--bs-primary)', '#fff', false],
    ['checked_in', '已報到', 'var(--bs-success)', '#fff', false],
    ['cancelled', '已取消', 'var(--bs-secondary-bg-subtle)', 'var(--bs-secondary-text-emphasis)', true],
    ['released', '已釋放', 'var(--bs-warning-bg-subtle)', 'var(--bs-warning-text-emphasis)', true],
  ])('%s 顯示為%s，有自己的配色', (status, label, background, text, struck) => {
    const event = bookingEvent({ ...booking, status })
    expect(statusLabel(status)).toBe(label)
    expect(event.backgroundColor).toBe(background)
    expect(event.textColor).toBe(text)
    expect(event.classNames?.includes('text-decoration-line-through')).toBe(struck)
  })

  it('自己的 Booking 標「我的」並加粗外框', () => {
    const event = bookingEvent({ ...booking, mine: true })
    expect(event.title).toBe('我的・週會')
    expect(event.classNames).toEqual(['border', 'border-3', 'border-dark'])
  })
})
