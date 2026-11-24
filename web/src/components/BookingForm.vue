<script setup lang="ts">
import { computed } from 'vue'
import type { ConflictingBooking } from '../lib/conflict'
import { isOpenDay, type BookingRules } from '../lib/slots'
import { utcToTaipeiTime } from '../lib/taipei'
import PeriodPicker, { type PeriodValue } from './PeriodPicker.vue'

export interface BookingFormValue {
  roomId: string
  period: PeriodValue
  subject: string
  attendees: number
}

// 建立預約和改期共用的表單；改期時主題顯示但唯讀
const props = defineProps<{
  rules: BookingRules
  rooms: { id: string; name: string; capacity: number | string }[]
  submitting: boolean
  submitLabel: string
  error: string | null
  conflict: ConflictingBooking | null
  subjectReadonly?: boolean
}>()
const model = defineModel<BookingFormValue>({ required: true })
defineEmits<{ submit: [] }>()

const canSubmit = computed(
  () =>
    !!model.value.roomId &&
    !!model.value.period.start &&
    !!model.value.period.end &&
    isOpenDay(props.rules, model.value.period.date),
)

// 用 computed 的 get/set 讓每個欄位各自更新 model
function field<K extends keyof BookingFormValue>(key: K) {
  return computed({
    get: () => model.value[key],
    set: (v) => (model.value = { ...model.value, [key]: v }),
  })
}
const roomId = field('roomId')
const period = field('period')
const subject = field('subject')
const attendees = field('attendees')
</script>

<template>
  <form class="card card-body vstack gap-3" @submit.prevent="$emit('submit')">
    <label class="form-label mb-0">
      會議室
      <select v-model="roomId" class="form-select" required data-testid="room">
        <option value="" disabled>選擇會議室</option>
        <option v-for="r in rooms" :key="r.id" :value="r.id">{{ r.name }}（容量 {{ r.capacity }} 人）</option>
      </select>
    </label>

    <div>
      <PeriodPicker v-model="period" :rules="rules" />
      <div v-if="conflict" class="alert alert-danger mt-2 mb-0" role="alert" data-testid="conflict">
        <div class="fw-bold">{{ error }}</div>
        <div>
          {{ utcToTaipeiTime(conflict.start) }}–{{ utcToTaipeiTime(conflict.end) }}（台北時間）&emsp;{{ conflict.subject }}&emsp;預約人：{{
            conflict.organizer.displayName
          }}
        </div>
        <RouterLink
          class="alert-link"
          :to="{ name: 'room-schedule', params: { id: roomId }, query: { date: period.date } }"
        >
          看這間會議室當天的時程
        </RouterLink>
      </div>
    </div>

    <div class="row g-2">
      <div class="col-12 col-md-8">
        <label class="form-label mb-0">
          主題
          <input
            v-model="subject"
            class="form-control"
            type="text"
            required
            :readonly="subjectReadonly"
            data-testid="subject"
          />
        </label>
      </div>
      <div class="col-12 col-md-4">
        <label class="form-label mb-0">
          預計人數
          <input v-model.number="attendees" class="form-control" type="number" min="1" required data-testid="attendees" />
        </label>
      </div>
    </div>

    <div v-if="error && !conflict" class="alert alert-danger mb-0" role="alert" data-testid="error">{{ error }}</div>

    <div>
      <button type="submit" class="btn btn-primary" :disabled="!canSubmit || submitting" data-testid="submit">
        {{ submitting ? '送出中…' : submitLabel }}
      </button>
    </div>
  </form>
</template>
