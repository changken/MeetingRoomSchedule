import { describe, expect, it } from 'vitest'
import { createKeyMap, type BookingContent } from './idempotency'

const base: BookingContent = {
  roomId: 'r1',
  start: '2026-11-20T01:00:00.000Z',
  end: '2026-11-20T02:00:00.000Z',
  subject: '週會',
  expectedAttendees: 4,
}

function setup() {
  let n = 0
  return createKeyMap(() => `key-${++n}`)
}

describe('Idempotency-Key 對照', () => {
  it('相同內容重試用同一把 key', () => {
    const keys = setup()
    expect(keys.keyFor(base)).toBe(keys.keyFor({ ...base }))
  })

  it('內容不同就用新的 key', () => {
    const keys = setup()
    const first = keys.keyFor(base)
    expect(keys.keyFor({ ...base, subject: '面試' })).not.toBe(first)
  })

  it('內容改了又改回來，仍然用原本那把 key', () => {
    const keys = setup()
    const first = keys.keyFor(base)
    keys.keyFor({ ...base, expectedAttendees: 6 })
    expect(keys.keyFor(base)).toBe(first)
  })

  it('表單關閉清掉對照後，相同內容拿到新的 key', () => {
    const keys = setup()
    const first = keys.keyFor(base)
    keys.clear()
    expect(keys.keyFor(base)).not.toBe(first)
  })

  it('預設用 crypto.randomUUID 產生 key', () => {
    const key = createKeyMap().keyFor(base)
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
  })
})
