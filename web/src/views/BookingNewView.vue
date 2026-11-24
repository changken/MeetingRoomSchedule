<script setup lang="ts">
import { onMounted, onUnmounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { ApiError, unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import BookingForm, { type BookingFormValue } from '../components/BookingForm.vue'
import { useAsync } from '../composables/useAsync'
import { conflictingBookingOf, type ConflictingBooking } from '../lib/conflict'
import { createKeyMap } from '../lib/idempotency'
import { parseSearchQuery } from '../lib/searchQuery'
import { currentTime } from '../lib/clock'
import { taipeiToUtcIso, utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'

const route = useRoute()
const rulesStore = useRulesStore()

const form = ref<BookingFormValue>({
  roomId: '',
  period: { date: utcToTaipeiDate(currentTime()), start: '', end: '' },
  subject: '',
  attendees: 1,
})

const statusLabel: Record<string, string> = { confirmed: '已預約', checked_in: '已報到' }

const setup = useAsync(async () => {
  const [rules, rooms] = await Promise.all([rulesStore.load(), unwrap(api.GET('/rooms'))])
  return { rules, rooms: rooms.filter((r) => r.isActive) }
})

// 表單開著的期間維護「送出內容 → key」的對照，關閉時清掉
const keys = createKeyMap()
onUnmounted(keys.clear)

const submitting = ref(false)
const created = ref<components['schemas']['CreateBookingResponse'] | null>(null)
const error = ref<string | null>(null)
const conflict = ref<ConflictingBooking | null>(null)

async function submit() {
  if (submitting.value) return
  submitting.value = true
  error.value = null
  conflict.value = null
  const { roomId, period, subject, attendees } = form.value
  const body = {
    roomId,
    start: taipeiToUtcIso(period.date, period.start),
    end: taipeiToUtcIso(period.date, period.end),
    subject,
    expectedAttendees: attendees,
  }
  try {
    // 失敗後重試，相同內容會用同一把 key，後端就不會建立第二筆
    const key = keys.keyFor(body)
    created.value = await unwrap(
      api.POST('/bookings', { body, params: { header: { 'Idempotency-Key': key } } }),
    )
  } catch (e) {
    // 409 重疊：保留表單內容，把擋住的預約顯示在時段欄位下方
    conflict.value = e instanceof ApiError ? conflictingBookingOf(e.problem) : null
    error.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    submitting.value = false
  }
}

function bookAgain() {
  created.value = null
  keys.clear()
}

// 從網址帶入會議室和時段；網址的值不可信，不合法的會被忽略，會議室也必須是啟用中的
async function init() {
  await setup.run()
  if (!setup.data.value) return
  const state = parseSearchQuery(route.query, setup.data.value.rules, [], utcToTaipeiDate(currentTime()))
  const wanted = route.query.roomId
  form.value = {
    ...form.value,
    period: { date: state.date, start: state.start, end: state.end },
    attendees: state.attendees,
    roomId: setup.data.value.rooms.some((r) => r.id === wanted) ? String(wanted) : '',
  }
}

onMounted(init)
</script>

<template>
  <AppLayout>
    <RouterLink :to="{ name: 'room-search' }" class="small">← 回到找會議室</RouterLink>
    <h1 class="h3 my-2">建立預約</h1>

    <div v-if="created" class="alert alert-success" role="status" data-testid="created">
      <h2 class="h5">預約成功</h2>
      <div>{{ created.room.name }}&emsp;{{ form.period.date }} {{ utcToTaipeiTime(created.start) }}–{{ utcToTaipeiTime(created.end) }}（台北時間）</div>
      <div>主題：{{ created.subject }}</div>
      <div>狀態：{{ statusLabel[created.status] ?? created.status }}</div>
      <button type="button" class="btn btn-outline-success btn-sm mt-2" @click="bookAgain">再預約一筆</button>
    </div>

    <AsyncState
      v-else
      :loading="setup.loading.value"
      :error="setup.error.value"
      :empty="false"
      empty-text=""
      @retry="init"
    >
      <BookingForm
        v-if="setup.data.value"
        v-model="form"
        :rules="setup.data.value.rules"
        :rooms="setup.data.value.rooms"
        :submitting="submitting"
        submit-label="預約"
        :error="error"
        :conflict="conflict"
        @submit="submit"
      />
    </AsyncState>
  </AppLayout>
</template>
