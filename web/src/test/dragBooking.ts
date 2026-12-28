// jsdom 做不出滑鼠拖拉（交給 Playwright），這裡重現 FullCalendar 放開後的狀態：方塊已在新位置，再呼叫 handler
import FullCalendar from '@fullcalendar/vue3'
import { flushPromises, type VueWrapper } from '@vue/test-utils'

function calendarOf(wrapper: VueWrapper) {
  return wrapper.findComponent(FullCalendar)
}

/** 畫面上這筆 Booking 的方塊目前的時段（UTC ISO）和能不能拖。 */
export function eventOf(wrapper: VueWrapper, id: string) {
  const event = calendarOf(wrapper).vm.getApi().getEventById(id)
  if (!event) return null
  return { start: event.start!.toISOString(), end: event.end!.toISOString(), editable: event.startEditable }
}

export async function dragBooking(
  wrapper: VueWrapper,
  id: string,
  start: string,
  end: string,
  handler: 'eventDrop' | 'eventResize' = 'eventDrop',
) {
  const calendar = calendarOf(wrapper)
  const event = calendar.vm.getApi().getEventById(id)!
  const before = { start: event.start!, end: event.end! }
  event.setDates(start, end)
  const revert = () => event.setDates(before.start, before.end)
  Reflect.apply(calendar.props('options')![handler]!, null, [{ event, revert }])
  await flushPromises()
}
