<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { ApiError, unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import PeriodPicker, { type PeriodValue } from '../components/PeriodPicker.vue'
import { useAsync } from '../composables/useAsync'
import { conflictingBookingOf, type ConflictingBooking } from '../lib/conflict'
import { createKeyMap } from '../lib/idempotency'
import { parseSearchQuery } from '../lib/searchQuery'
import { isOpenDay } from '../lib/slots'
import { taipeiToUtcIso, utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'

const route = useRoute()
const rulesStore = useRulesStore()

const roomId = ref('')
const period = ref<PeriodValue>({ date: utcToTaipeiDate(new Date()), start: '', end: '' })
const subject = ref('')
const attendees = ref(1)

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

const canSubmit = computed(
  () =>
    !!setup.data.value &&
    !!roomId.value &&
    !!period.value.start &&
    !!period.value.end &&
    isOpenDay(setup.data.value.rules, period.value.date),
)

async function submit() {
  if (submitting.value) return
  submitting.value = true
  error.value = null
  conflict.value = null
  const body = {
    roomId: roomId.value,
    start: taipeiToUtcIso(period.value.date, period.value.start),
    end: taipeiToUtcIso(period.value.date, period.value.end),
    subject: subject.value,
    expectedAttendees: attendees.value,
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
  const state = parseSearchQuery(route.query, setup.data.value.rules, [], utcToTaipeiDate(new Date()))
  period.value = { date: state.date, start: state.start, end: state.end }
  attendees.value = state.attendees
  const wanted = route.query.roomId
  roomId.value = setup.data.value.rooms.some((r) => r.id === wanted) ? String(wanted) : ''
}

onMounted(init)
</script>

<template>
  <AppLayout>
    <RouterLink :to="{ name: 'room-search' }" class="small">← 回到找會議室</RouterLink>
    <h1 class="h3 my-2">建立預約</h1>

    <div v-if="created" class="alert alert-success" role="status" data-testid="created">
      <h2 class="h5">預約成功</h2>
      <div>{{ created.room.name }}　{{ period.date }} {{ utcToTaipeiTime(created.start) }}–{{ utcToTaipeiTime(created.end) }}（台北時間）</div>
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
      <form v-if="setup.data.value" class="card card-body vstack gap-3" @submit.prevent="submit">
        <label class="form-label mb-0">
          會議室
          <select v-model="roomId" class="form-select" required data-testid="room">
            <option value="" disabled>選擇會議室</option>
            <option v-for="r in setup.data.value.rooms" :key="r.id" :value="r.id">
              {{ r.name }}（容量 {{ r.capacity }} 人）
            </option>
          </select>
        </label>

        <div>
          <PeriodPicker v-model="period" :rules="setup.data.value.rules" />
          <div v-if="conflict" class="alert alert-danger mt-2 mb-0" role="alert" data-testid="conflict">
            <div class="fw-bold">{{ error }}</div>
            <div>
              {{ utcToTaipeiTime(conflict.start) }}–{{ utcToTaipeiTime(conflict.end) }}（台北時間）　{{ conflict.subject }}　預約人：{{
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
              <input v-model="subject" class="form-control" type="text" required data-testid="subject" />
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
            {{ submitting ? '送出中…' : '預約' }}
          </button>
        </div>
      </form>
    </AsyncState>
  </AppLayout>
</template>
