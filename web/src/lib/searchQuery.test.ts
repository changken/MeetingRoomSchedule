import { describe, expect, it } from 'vitest'
import { parseSearchQuery, toSearchQuery } from './searchQuery'
import type { BookingRules } from './slots'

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
const known = ['projector', 'whiteboard']
const today = '2026-11-19'

describe('找空房條件和網址互轉', () => {
  it('合法的網址還原成搜尋條件', () => {
    const state = parseSearchQuery(
      { date: '2026-11-20', start: '09:00', end: '10:00', attendees: '4', equipment: ['projector'] },
      rules,
      known,
      today,
    )
    expect(state).toEqual({ date: '2026-11-20', start: '09:00', end: '10:00', attendees: 4, equipment: ['projector'] })
  })

  it('沒有任何參數時用預設值', () => {
    expect(parseSearchQuery({}, rules, known, today)).toEqual({
      date: today,
      start: '',
      end: '',
      attendees: 1,
      equipment: [],
    })
  })

  it('壞掉的日期改用今天', () => {
    for (const date of ['abc', '2026-13-40', '2026-02-30', '<script>', '']) {
      expect(parseSearchQuery({ date }, rules, known, today).date).toBe(today)
    }
  })

  it('不在選項裡的時間會被忽略；結束時間不合開始時間也會被忽略', () => {
    expect(parseSearchQuery({ start: '09:10', end: '10:00' }, rules, known, today)).toMatchObject({
      start: '',
      end: '',
    })
    expect(parseSearchQuery({ start: '09:00', end: '14:00' }, rules, known, today)).toMatchObject({
      start: '09:00',
      end: '',
    })
  })

  it('壞掉的人數改用 1', () => {
    for (const attendees of ['-3', '0', '1.5', 'abc', '']) {
      expect(parseSearchQuery({ attendees }, rules, known, today).attendees).toBe(1)
    }
  })

  it('不存在的設備代碼會被濾掉，重複的只留一個', () => {
    const state = parseSearchQuery({ equipment: ['projector', 'hacker', 'projector'] }, rules, known, today)
    expect(state.equipment).toEqual(['projector'])
  })

  it('單一設備（字串而非陣列）也能還原', () => {
    expect(parseSearchQuery({ equipment: 'whiteboard' }, rules, known, today).equipment).toEqual(['whiteboard'])
  })

  it('搜尋條件轉成網址再還原，結果不變', () => {
    const state = { date: '2026-11-20', start: '09:00', end: '10:00', attendees: 6, equipment: ['projector'] }
    expect(parseSearchQuery(toSearchQuery(state), rules, known, today)).toEqual(state)
  })
})
