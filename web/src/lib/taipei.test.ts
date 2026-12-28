import { describe, expect, it } from 'vitest'
import { addDays, taipeiToUtcIso, utcToTaipeiDate, utcToTaipeiTime, weekdayOf } from './taipei'

describe('台北時間和 UTC 換算', () => {
  it('台北 09:00 是 UTC 01:00', () => {
    expect(taipeiToUtcIso('2026-11-20', '09:00')).toBe('2026-11-20T01:00:00.000Z')
  })

  it('台北凌晨會換到 UTC 前一天', () => {
    expect(taipeiToUtcIso('2026-11-20', '00:00')).toBe('2026-11-19T16:00:00.000Z')
  })

  it('UTC 換回台北的時間', () => {
    expect(utcToTaipeiTime('2026-11-20T01:00:00Z')).toBe('09:00')
    expect(utcToTaipeiTime('2026-11-19T16:00:00Z')).toBe('00:00')
  })

  it('UTC 換回台北的日期，跨日時日期要加一天', () => {
    expect(utcToTaipeiDate('2026-11-19T16:00:00Z')).toBe('2026-11-20')
    expect(utcToTaipeiDate('2026-11-19T15:59:00Z')).toBe('2026-11-19')
  })

  it('來回換算結果不變', () => {
    const iso = taipeiToUtcIso('2026-12-01', '17:45')
    expect(utcToTaipeiDate(iso)).toBe('2026-12-01')
    expect(utcToTaipeiTime(iso)).toBe('17:45')
  })

  it('不受瀏覽器時區影響', () => {
    // 結果只看 Intl 的 Asia/Taipei，所以固定在這個時間點上不論機器時區都相同
    expect(utcToTaipeiTime('2026-07-01T00:30:00Z')).toBe('08:30')
  })

  it('日期加天數可以跨月、跨年', () => {
    expect(addDays('2026-10-31', 1)).toBe('2026-11-01')
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01')
    expect(addDays('2026-11-01', -1)).toBe('2026-10-31')
  })

  it('星期幾：0 是星期日', () => {
    expect(weekdayOf('2026-11-22')).toBe(0)
    expect(weekdayOf('2026-11-23')).toBe(1)
    expect(weekdayOf('2026-11-21')).toBe(6)
  })
})
