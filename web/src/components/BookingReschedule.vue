<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { ApiError, unwrap } from '../api/unwrap'
import { useAsync } from '../composables/useAsync'
import { conflictingBookingOf, type ConflictingBooking } from '../lib/conflict'
import { taipeiToUtcIso, utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'
import AsyncState from './AsyncState.vue'
import BookingForm, { type BookingFormValue } from './BookingForm.vue'

// 改期：重用建立預約的表單並帶入現值，主題唯讀。改期後還是同一筆預約（Id 不變）
// backLabel 是回到原畫面那顆按鈕的文字，會議室時程和我的預約不同
const props = withDefaults(defineProps<{ booking: components['schemas']['GetMyBookingsResponse']; backLabel?: string }>(), {
  backLabel: '回到我的預約',
})
const emit = defineEmits<{ done: []; cancel: [] }>()

const rulesStore = useRulesStore()
const form = ref<BookingFormValue>({
  roomId: props.booking.room.id,
  period: {
    date: utcToTaipeiDate(props.booking.start),
    start: utcToTaipeiTime(props.booking.start),
    end: utcToTaipeiTime(props.booking.end),
  },
  subject: props.booking.subject,
  attendees: Number(props.booking.expectedAttendees),
})

const setup = useAsync(async () => {
  const [rules, rooms] = await Promise.all([rulesStore.load(), unwrap(api.GET('/rooms'))])
  return { rules, rooms: rooms.filter((r) => r.isActive) }
})

const submitting = ref(false)
const error = ref<string | null>(null)
const conflict = ref<ConflictingBooking | null>(null)

async function submit() {
  if (submitting.value) return
  submitting.value = true
  error.value = null
  conflict.value = null
  const { roomId, period, attendees } = form.value
  try {
    await unwrap(
      api.POST('/bookings/{id}/reschedule', {
        params: { path: { id: props.booking.id } },
        body: {
          roomId,
          start: taipeiToUtcIso(period.date, period.start),
          end: taipeiToUtcIso(period.date, period.end),
          expectedAttendees: attendees,
        },
      }),
    )
    emit('done')
  } catch (e) {
    // 409 重疊：和建立預約一樣，保留表單，顯示擋住的預約；原本的預約不變
    conflict.value = e instanceof ApiError ? conflictingBookingOf(e.problem) : null
    error.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    submitting.value = false
  }
}

onMounted(setup.run)
</script>

<template>
  <h1 class="h3 mb-3">改期</h1>
  <AsyncState :loading="setup.loading.value" :error="setup.error.value" :empty="false" empty-text="" @retry="setup.run">
    <BookingForm
      v-if="setup.data.value"
      v-model="form"
      :rules="setup.data.value.rules"
      :rooms="setup.data.value.rooms"
      :submitting="submitting"
      submit-label="改期"
      :error="error"
      :conflict="conflict"
      subject-readonly
      @submit="submit"
    />
  </AsyncState>
  <button type="button" class="btn btn-link mt-2" data-testid="reschedule-back" @click="emit('cancel')">{{ backLabel }}</button>
</template>
