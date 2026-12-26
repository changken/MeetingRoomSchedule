<script setup lang="ts">
// 週的切換（上一週、下一週、今天、直接選日期）和週檢視／清單切換；狀態由父層寫進網址
import { computed } from 'vue'
import type { CalendarMode } from '../composables/useCalendarQuery'
import { weekRange } from '../lib/calendar'
import { currentTime } from '../lib/clock'
import { addDays, utcToTaipeiDate } from '../lib/taipei'

// hideWeek：清單是分頁歷史、不分週時，收掉週的切換和週範圍
const props = defineProps<{ date: string; mode: CalendarMode; hideWeek?: boolean }>()
const emit = defineEmits<{ 'update:date': [date: string]; 'update:mode': [mode: CalendarMode] }>()

const modes: { value: CalendarMode; label: string }[] = [
  { value: 'week', label: '週檢視' },
  { value: 'list', label: '清單' },
]

const label = computed(() => {
  const { from, to } = weekRange(props.date)
  return `${from} – ${addDays(to, -1)}`
})

function pick(value: string) {
  // 日期欄位被清空時不動
  if (value) emit('update:date', value)
}
</script>

<template>
  <div class="d-flex flex-wrap align-items-end justify-content-between gap-2 mb-2">
    <div v-if="!hideWeek" class="d-flex flex-wrap align-items-end gap-2">
      <div class="btn-group btn-group-sm">
        <button type="button" class="btn btn-outline-secondary" data-testid="prev-week" @click="emit('update:date', addDays(date, -7))">上一週</button>
        <button type="button" class="btn btn-outline-secondary" data-testid="this-week" @click="emit('update:date', utcToTaipeiDate(currentTime()))">今天</button>
        <button type="button" class="btn btn-outline-secondary" data-testid="next-week" @click="emit('update:date', addDays(date, 7))">下一週</button>
      </div>
      <label class="form-label mb-0">
        日期（台北時間）
        <input class="form-control form-control-sm" type="date" data-testid="calendar-date" :value="date" @change="pick(($event.target as HTMLInputElement).value)" />
      </label>
    </div>
    <div class="btn-group btn-group-sm ms-auto">
      <button
        v-for="m in modes"
        :key="m.value"
        type="button"
        class="btn btn-outline-primary"
        :class="{ active: mode === m.value }"
        :aria-pressed="mode === m.value"
        :data-testid="`mode-${m.value}`"
        @click="emit('update:mode', m.value)"
      >
        {{ m.label }}
      </button>
    </div>
  </div>
  <div v-if="!hideWeek" class="fw-bold" data-testid="week-label">{{ label }}</div>
</template>
