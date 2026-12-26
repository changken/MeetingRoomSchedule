<script setup lang="ts">
// 週檢視的 FullCalendar 包裝（ADR 0007）。會議室時程和我的預約共用；沒有資料、載入中時週格線仍然在。
import bootstrap5Plugin from '@fullcalendar/bootstrap5'
import type { CalendarOptions, EventInput } from '@fullcalendar/core'
import zhTwLocale from '@fullcalendar/core/locales/zh-tw'
import interactionPlugin from '@fullcalendar/interaction'
import listPlugin from '@fullcalendar/list'
import luxon3Plugin from '@fullcalendar/luxon3'
import timeGridPlugin from '@fullcalendar/timegrid'
import FullCalendar from '@fullcalendar/vue3'
import { computed } from 'vue'
import type { CalendarMode } from '../composables/useCalendarQuery'
import { calendarSettings, weekRange } from '../lib/calendar'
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
const emit = defineEmits<{ open: [id: string]; select: [start: Date, end: Date] }>()

const timeFormat = { hour: '2-digit', minute: '2-digit', hour12: false } as const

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
  events: props.events,
  eventInteractive: true,
  eventClick: (arg) => emit('open', arg.event.id),
  selectable: !!props.selectAllow,
  selectMirror: true,
  // 要實際拖動才算選取，單擊空白格不帶到建立預約
  selectMinDistance: 5,
  selectAllow: (span) => !!props.selectAllow?.(span.start, span.end),
  select: (arg) => emit('select', arg.start, arg.end),
}))
</script>

<template>
  <div class="small text-body-secondary" role="status" data-testid="calendar-status">{{ loading ? '載入中…' : '\u00a0' }}</div>
  <FullCalendar :key="`${weekRange(date).from}-${mode}`" :options="options" />
</template>
