import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import WeekCalendar from './WeekCalendar.vue'
import { rules } from '../test/rules'

const event = { id: 'b1', title: '週會', start: '2026-11-20T01:00:00Z', end: '2026-11-20T02:30:00Z' }

let wrapper: VueWrapper
afterEach(() => wrapper.unmount())

async function mountCalendar() {
  wrapper = mount(WeekCalendar, { props: { date: '2026-11-20', mode: 'week', rules, events: [event] } })
  await flushPromises()
  return wrapper
}

describe('週行事曆', () => {
  it('事件的時間用規則的時區顯示', async () => {
    await mountCalendar()
    // 只看事件本身：時間軸的標籤本來就有 09:00
    const text = wrapper.find('.fc-event').text()
    expect(text).toContain('09:00')
    expect(text).toContain('週會')
  })
})
