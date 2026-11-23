<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import BookingReschedule from '../components/BookingReschedule.vue'
import Modal from '../components/Modal.vue'
import { useAsync } from '../composables/useAsync'
import { canCancel, canCheckIn, canReschedule } from '../lib/bookingActions'
import { utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'

type MyBooking = components['schemas']['GetMyBookingsResponse']

const PAGE_SIZE = 20
const statusLabel: Record<string, string> = {
  confirmed: '已預約',
  checked_in: '已報到',
  cancelled: '已取消',
  released: '已釋放',
}

const rulesStore = useRulesStore()
const page = ref(1)

// 按鈕顯示條件要跟著時間走，所以載入時和定時都更新「現在」
const now = ref(new Date())
const timer = setInterval(() => (now.value = new Date()), 30_000)
onUnmounted(() => clearInterval(timer))

const list = useAsync(async () => {
  const [rules, result] = await Promise.all([
    rulesStore.load(),
    unwrap(api.GET('/bookings/mine', { params: { query: { page: page.value, pageSize: PAGE_SIZE } } })),
  ])
  now.value = new Date()
  return { rules, ...result }
})

const items = computed(() => list.data.value?.items ?? [])

function go(delta: number) {
  page.value += delta
  void list.run()
}

// 報到、取消、改期後都重新載入，畫面以後端的狀態為準
const actionError = ref<string | null>(null)
const busyId = ref<string | null>(null)

async function checkIn(b: MyBooking) {
  busyId.value = b.id
  actionError.value = null
  try {
    await unwrap(api.POST('/bookings/{id}/check-in', { params: { path: { id: b.id } } }))
  } catch (e) {
    actionError.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    busyId.value = null
  }
  await list.run()
}

const cancelling = ref<MyBooking | null>(null)
const reason = ref('')
const cancelError = ref<string | null>(null)
const cancelBusy = ref(false)

function openCancel(b: MyBooking) {
  cancelling.value = b
  reason.value = ''
  cancelError.value = null
}

async function confirmCancel() {
  if (!cancelling.value || cancelBusy.value) return
  cancelBusy.value = true
  cancelError.value = null
  let ok = false
  try {
    await unwrap(
      api.POST('/bookings/{id}/cancel', {
        params: { path: { id: cancelling.value.id } },
        body: { reason: reason.value.trim() || null },
      }),
    )
    ok = true
  } catch (e) {
    // 過了報到截止才取消，後端回「預約已被釋放」，原樣顯示在對話框裡
    cancelError.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    cancelBusy.value = false
  }
  if (ok) cancelling.value = null
  await list.run()
}

const rescheduling = ref<MyBooking | null>(null)

function rescheduled() {
  rescheduling.value = null
  void list.run()
}

onMounted(list.run)
</script>

<template>
  <AppLayout>
    <BookingReschedule v-if="rescheduling" :booking="rescheduling" @done="rescheduled" @cancel="rescheduling = null" />
    <template v-else>
      <h1 class="h3 mb-3">我的預約</h1>
      <div v-if="actionError" class="alert alert-danger" role="alert" data-testid="action-error">{{ actionError }}</div>
      <AsyncState
        :loading="list.loading.value"
        :error="list.error.value"
        :empty="!!list.data.value && items.length === 0"
        empty-text="還沒有預約"
        @retry="list.run"
      >
        <template v-if="list.data.value">
          <ul class="list-group mb-3">
            <li v-for="b in items" :key="b.id" class="list-group-item" data-testid="booking">
              <div class="d-flex flex-wrap justify-content-between gap-2">
                <div>
                  <div class="fw-bold">{{ b.subject }}</div>
                  <div>{{ b.room.name }}　{{ utcToTaipeiDate(b.start) }} {{ utcToTaipeiTime(b.start) }}–{{ utcToTaipeiTime(b.end) }}（台北時間）</div>
                  <div v-if="b.cancellation" class="small text-body-secondary" data-testid="cancellation">
                    取消者：{{ b.cancellation.cancelledBy.displayName
                    }}<template v-if="b.cancellation.reason">　原因：{{ b.cancellation.reason }}</template>
                  </div>
                </div>
                <div class="text-end">
                  <span class="badge text-bg-secondary" data-testid="status">{{ statusLabel[b.status] ?? b.status }}</span>
                  <div class="d-flex gap-1 mt-2 justify-content-end">
                    <button
                      v-if="canCheckIn(b, list.data.value.rules, now)"
                      type="button"
                      class="btn btn-success btn-sm"
                      :disabled="busyId === b.id"
                      data-testid="check-in"
                      @click="checkIn(b)"
                    >
                      報到
                    </button>
                    <button
                      v-if="canReschedule(b, now)"
                      type="button"
                      class="btn btn-outline-primary btn-sm"
                      data-testid="reschedule"
                      @click="rescheduling = b"
                    >
                      改期
                    </button>
                    <button
                      v-if="canCancel(b, list.data.value.rules, now)"
                      type="button"
                      class="btn btn-outline-danger btn-sm"
                      data-testid="cancel"
                      @click="openCancel(b)"
                    >
                      取消
                    </button>
                  </div>
                </div>
              </div>
            </li>
          </ul>
          <nav class="d-flex justify-content-between align-items-center">
            <button type="button" class="btn btn-outline-secondary btn-sm" :disabled="!list.data.value.hasPreviousPage" data-testid="prev" @click="go(-1)">上一頁</button>
            <span class="small text-body-secondary">第 {{ list.data.value.page }} 頁，共 {{ list.data.value.totalCount }} 筆</span>
            <button type="button" class="btn btn-outline-secondary btn-sm" :disabled="!list.data.value.hasNextPage" data-testid="next" @click="go(1)">下一頁</button>
          </nav>
        </template>
      </AsyncState>
    </template>

    <Modal v-if="cancelling" title="取消預約" @close="cancelling = null">
      <p>確定要取消「{{ cancelling.subject }}」嗎？</p>
      <label class="form-label mb-0 w-100">
        原因（選填）
        <input v-model="reason" class="form-control" type="text" data-testid="cancel-reason" />
      </label>
      <div v-if="cancelError" class="alert alert-danger mt-3 mb-0" role="alert" data-testid="cancel-error">{{ cancelError }}</div>
      <template #footer>
        <button type="button" class="btn btn-secondary" @click="cancelling = null">不取消</button>
        <button type="button" class="btn btn-danger" :disabled="cancelBusy" data-testid="cancel-confirm" @click="confirmCancel">確定取消</button>
      </template>
    </Modal>
  </AppLayout>
</template>
