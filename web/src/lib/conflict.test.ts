import { describe, expect, it } from 'vitest'
import { conflictingBookingOf } from './conflict'

describe('409 的衝突預約', () => {
  it('取出後端附上的衝突預約', () => {
    const problem = {
      detail: '該時段已被預約',
      conflictingBooking: {
        id: 'b1',
        subject: '面試',
        organizer: { id: 'e1', displayName: 'Bob' },
        start: '2026-11-20T01:00:00Z',
        end: '2026-11-20T02:00:00Z',
      },
    }
    expect(conflictingBookingOf(problem)?.subject).toBe('面試')
    expect(conflictingBookingOf(problem)?.organizer.displayName).toBe('Bob')
  })

  it('沒有附衝突預約時回 null（例如查不到時只有 detail）', () => {
    expect(conflictingBookingOf({ detail: '該時段已被預約' })).toBeNull()
    expect(conflictingBookingOf(undefined)).toBeNull()
  })

  it('衝突預約缺少預約人名稱時當作沒有附', () => {
    const problem = { conflictingBooking: { id: 'b1', subject: '面試', organizer: {}, start: 'a', end: 'b' } }
    expect(conflictingBookingOf(problem)).toBeNull()
  })
})
