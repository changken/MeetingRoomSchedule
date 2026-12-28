<script setup lang="ts">
// 週檢視的 FullCalendar 包裝（ADR 0007）。會議室時程和我的預約共用；沒有資料、載入中時週格線仍然在。
import bootstrap5Plugin from '@fullcalendar/bootstrap5'
import type { CalendarOptions, EventDropArg, EventInput } from '@fullcalendar/core'
import zhTwLocale from '@fullcalendar/core/locales/zh-tw'
import interactionPlugin, { type EventResizeDoneArg } from '@fullcalendar/interaction'
import listPlugin from '@fullcalendar/list'
import luxon3Plugin from '@fullcalendar/luxon3'
import timeGridPlugin from '@fullcalendar/timegrid'
import FullCalendar from '@fullcalendar/vue3'
import { computed, ref, shallowRef, watch } from 'vue'
import type { CalendarMode } from '../composables/useCalendarQuery'
import { calendarSettings, canSelect, weekRange } from '../lib/calendar'
import { currentTime } from '../lib/clock'
import type { BookingRules } from '../lib/slots'

const props = defineProps<{
  date: string
  mode: CalendarMode
  rules: BookingRules
  events: EventInput[]
  loading?: boolean
  // 有給才能拖拉選取空白時段；回傳 false 的範圍選不起來
  selectAllow?: (start: Date, end: Date) => boolean
}>()
// move：拖移或拉上下緣後放開。方塊先還原，要不要留在新位置由父層透過 events 決定
const emit = defineEmits<{
  open: [id: string]
  select: [start: Date, end: Date]
  move: [id: string, start: Date, end: Date]
}>()

const timeFormat = { hour: '2-digit', minute: '2-digit', hour12: false } as const

const calendarKey = computed(() => `${weekRange(props.date).from}-${props.mode}`)

// 拖到一半換掉 events 會打斷手勢，所以先留著舊的，放開後才換。拖到一半換週會重掛，等不到放開，這時也要解除
const dragging = ref(false)
watch(calendarKey, () => (dragging.value = false))
const shownEvents = shallowRef(props.events)
watch([() => props.events, dragging], () => {
  if (!dragging.value) shownEvents.value = props.events
})

function drop({ event, revert }: EventDropArg | EventResizeDoneArg) {
  const { id, start, end } = event
  revert()
  if (start && end) emit('move', id, start, end)
}

const options = computed<CalendarOptions>(() => ({
  ...calendarSettings(props.rules),
  plugins: [timeGridPlugin, listPlugin, interactionPlugin, bootstrap5Plugin, luxon3Plugin],
  themeSystem: 'bootstrap5',
  headerToolbar: false,
  locale: zhTwLocale,
  // initialView、initialDate 只在初始化生效，換週或換模式靠 template 的 key 重掛
  initialView: props.mode === 'list' ? 'listWeek' : 'timeGridWeek',
  initialDate: props.date,
  allDaySlot: false,
  // 我的預約裡已取消和有效的預約可能同時段，並排才看得清楚
  slotEventOverlap: false,
  height: 'auto',
  now: () => currentTime(),
  eventTimeFormat: timeFormat,
  slotLabelFormat: timeFormat,
  noEventsText: props.loading ? '載入中…' : '這週沒有預約',
  events: shownEvents.value,
  eventInteractive: true,
  eventClick: (arg) => emit('open', arg.event.id),
  selectable: !!props.selectAllow,
  selectMirror: true,
  // 要實際拖動才算選取，單擊空白格不帶到建立預約
  selectMinDistance: 5,
  selectAllow: (span) => !!props.selectAllow?.(span.start, span.end),
  select: (arg) => emit('select', arg.start, arg.end),
  // 逐筆能不能拖由事件的 editable 決定。能放的位置跟拖拉空白時段一樣；不擋重疊，撞期由後端判斷
  eventResizableFromStart: true,
  eventAllow: (span) => canSelect(span.start, span.end, currentTime(), props.rules),
  eventDragStart: () => (dragging.value = true),
  eventDragStop: () => (dragging.value = false),
  eventResizeStart: () => (dragging.value = true),
  eventResizeStop: () => (dragging.value = false),
  eventDrop: drop,
  eventResize: drop,
}))
</script>

<template>
  <div class="small text-body-secondary" role="status" data-testid="calendar-status">{{ loading ? '載入中…' : '\u00a0' }}</div>
  <FullCalendar :key="calendarKey" :options="options" />
</template>
