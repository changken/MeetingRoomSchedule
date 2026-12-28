<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import BookingActions from '../components/BookingActions.vue'
import BookingDetailModal from '../components/BookingDetailModal.vue'
import BookingReschedule from '../components/BookingReschedule.vue'
import CalendarToolbar from '../components/CalendarToolbar.vue'
import CancelDialog from '../components/CancelDialog.vue'
import DragRescheduleDialog from '../components/DragRescheduleDialog.vue'
import WeekCalendar from '../components/WeekCalendar.vue'
import { useAsync } from '../composables/useAsync'
import { useBookingActions } from '../composables/useBookingActions'
import { useCalendarQuery } from '../composables/useCalendarQuery'
import { useDragReschedule } from '../composables/useDragReschedule'
import { isActive, statusLabel } from '../lib/bookingStatus'
import { bookingEvent, weekRange } from '../lib/calendar'
import { isRealDate } from '../lib/searchQuery'
import { addDays, utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'

type MyBooking = components['schemas']['GetMyBookingsResponse']

const PAGE_SIZE = 20
// 週檢視一次拿完整週；100 是後端的 pageSize 上限
const WEEK_PAGE_SIZE = 100

const rulesStore = useRulesStore()
const { date, mode, param, setQuery } = useCalendarQuery()
const week = computed(() => weekRange(date.value))
const page = ref(1)

// 只用在週檢視：清單是分頁的，前端過濾會讓每頁筆數和總數對不上
const hideInactiveParam = param('hideInactive')
const hideInactive = computed(() => hideInactiveParam.value === '1')

// 清單的起訖日期，網址和畫面上兩天都包含；不合法就當沒帶
const fromParam = param('from')
const toParam = param('to')
const dateOrNone = (value: string | undefined) => (value && isRealDate(value) ? value : undefined)
const listFrom = computed(() => dateOrNone(fromParam.value))
const listTo = computed(() => dateOrNone(toParam.value))

// Modal、報到、取消、改期的狀態和會議室時程共用。items 和 list 在下面才宣告，這裡只在之後才會呼叫到。
// 傳沒過濾過的 items：重新載入後變成已釋放、又勾了隱藏時，Modal 和錯誤訊息不能跟著消失
const {
  touch,
  openId,
  opened,
  open,
  close,
  actionsFor,
  openedHasAction,
  actionError,
  busyId,
  checkIn,
  cancelling,
  startCancel,
  cancelDone,
  rescheduling,
  startReschedule,
  rescheduled,
} = useBookingActions<MyBooking>(
  () => items.value,
  () => list.run(),
)

const list = useAsync(async () => {
  const query =
    mode.value === 'week'
      ? { ...week.value, page: 1, pageSize: WEEK_PAGE_SIZE }
      : {
          page: page.value,
          pageSize: PAGE_SIZE,
          from: listFrom.value,
          // API 的 to 不含當天
          to: listTo.value && addDays(listTo.value, 1),
        }
  const [, result] = await Promise.all([
    rulesStore.load(),
    unwrap(api.GET('/bookings/mine', { params: { query } })),
  ])
  touch()
  return result
})

// 只在週的資料到齊後提示；載入中手上還是上一次（可能是清單）的結果
const tooMany = computed(() => mode.value === 'week' && !list.loading.value && !!list.data.value?.hasNextPage)

// 切換模式、換週、改清單的日期篩選才重新載入，並回到第一頁
watch(
  () => (mode.value === 'week' ? week.value.from : `list:${listFrom.value}:${listTo.value}`),
  () => {
    page.value = 1
    openId.value = null
    void list.run()
  },
  { immediate: true },
)

const items = computed(() => list.data.value?.items ?? [])

const {
  move: dragMove,
  place,
  start: startDragMove,
  close: closeDragMove,
  confirm: confirmDragMove,
  canOpenForm,
  openingForm,
  openForm,
} = useDragReschedule<MyBooking>({
  items: () => items.value,
  canDrag: (b) => mode.value === 'week' && actionsFor(b).reschedule,
  roomOf: (b) => b.room,
  reload: () => list.run(),
  findMine: async (b) => b,
  openForm: startReschedule,
})
const events = computed(() =>
  (hideInactive.value ? items.value.filter((b) => isActive(b.status)) : items.value)
    .map(place)
    .map(({ id, subject, room, status, start, end, draggable }) =>
      bookingEvent({ id, subject, roomName: room.name, status, start, end, draggable }),
    ),
)

function setFilterDate(name: 'from' | 'to', event: Event) {
  if (event.target instanceof HTMLInputElement) setQuery({ [name]: event.target.value || undefined })
}

function go(delta: number) {
  page.value += delta
  void list.run()
}
</script>

<template>
  <AppLayout>
    <BookingReschedule v-if="rescheduling" :booking="rescheduling" @done="rescheduled" @cancel="rescheduling = null" />
    <template v-else>
      <h1 class="h3 mb-3">我的預約</h1>
      <CalendarToolbar
        :date="date"
        :mode="mode"
        :hide-week="mode === 'list'"
        @update:date="setQuery({ date: $event })"
        @update:mode="setQuery({ view: $event })"
      />
      <div v-if="actionError && !opened" class="alert alert-danger" role="alert" data-testid="action-error">{{ actionError }}</div>
      <div v-if="mode === 'week'" class="form-check my-2">
        <input
          id="hide-inactive"
          class="form-check-input"
          type="checkbox"
          data-testid="hide-inactive"
          :checked="hideInactive"
          @change="setQuery({ hideInactive: ($event.target as HTMLInputElement).checked ? '1' : undefined })"
        />
        <label class="form-check-label" for="hide-inactive">隱藏已取消和已釋放</label>
      </div>
      <!-- 放在 AsyncState 外面：載入中欄位不能消失，後端擋下時也要能改 -->
      <div v-if="mode === 'list'" class="d-flex flex-wrap gap-2 my-2">
        <label class="form-label mb-0">
          起日（台北時間）
          <input class="form-control form-control-sm" type="date" data-testid="filter-from" :value="listFrom" @change="setFilterDate('from', $event)" />
        </label>
        <label class="form-label mb-0">
          訖日（含當天）
          <input class="form-control form-control-sm" type="date" data-testid="filter-to" :value="listTo" @change="setFilterDate('to', $event)" />
        </label>
      </div>
      <div v-if="tooMany" class="alert alert-warning" role="alert" data-testid="too-many">本週預約過多，請改用清單</div>
      <!-- 週格線不放進 AsyncState：載入中和沒有預約時都要在。規則還沒到或載入失敗才換成狀態畫面 -->
      <WeekCalendar
        v-if="mode === 'week' && !list.error.value && rulesStore.rules"
        :date="date"
        :mode="mode"
        :rules="rulesStore.rules"
        :events="events"
        :loading="list.loading.value"
        @open="open"
        @move="startDragMove"
      />
      <AsyncState
        v-else
        :loading="list.loading.value"
        :error="list.error.value"
        :empty="mode === 'list' && !!list.data.value && items.length === 0"
        :empty-text="listFrom || listTo ? '這段期間沒有預約' : '還沒有預約'"
        @retry="list.run"
      >
        <template v-if="mode === 'list' && list.data.value">
          <ul class="list-group mb-3">
            <li v-for="b in items" :key="b.id" class="list-group-item" data-testid="booking">
              <div class="d-flex flex-wrap justify-content-between gap-2">
                <div>
                  <button type="button" class="btn btn-link p-0 fw-bold text-start" data-testid="open-booking" @click="open(b.id)">
                    {{ b.subject }}
                  </button>
                  <div>{{ b.room.name }}&emsp;{{ utcToTaipeiDate(b.start) }} {{ utcToTaipeiTime(b.start) }}–{{ utcToTaipeiTime(b.end) }}（台北時間）</div>
                  <div v-if="b.cancellation" class="small text-body-secondary" data-testid="cancellation">
                    取消者：{{ b.cancellation.cancelledBy.displayName
                    }}<template v-if="b.cancellation.reason">&emsp;原因：{{ b.cancellation.reason }}</template>
                  </div>
                </div>
                <div class="text-end">
                  <span class="badge text-bg-secondary" data-testid="status">{{ statusLabel(b.status) }}</span>
                  <div class="d-flex gap-1 mt-2 justify-content-end">
                    <BookingActions
                      :actions="actionsFor(b)"
                      :busy="busyId === b.id"
                      @check-in="checkIn(b)"
                      @reschedule="startReschedule(b)"
                      @cancel="startCancel(b)"
                    />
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

    <BookingDetailModal
      v-if="opened"
      :subject="opened.subject"
      :room-name="opened.room.name"
      :start="opened.start"
      :end="opened.end"
      :status="opened.status"
      :error="actionError"
      @close="close"
    >
      <dt class="col-4">預計人數</dt>
      <dd class="col-8">{{ opened.expectedAttendees }}</dd>
      <template v-if="opened.cancellation">
        <dt class="col-4">取消者</dt>
        <dd class="col-8">{{ opened.cancellation.cancelledBy.displayName }}</dd>
        <template v-if="opened.cancellation.reason">
          <dt class="col-4">原因</dt>
          <dd class="col-8">{{ opened.cancellation.reason }}</dd>
        </template>
      </template>
      <template v-if="openedHasAction" #footer>
        <BookingActions
          :actions="actionsFor(opened)"
          :busy="busyId === opened.id"
          @check-in="checkIn(opened)"
          @reschedule="startReschedule(opened)"
          @cancel="startCancel(opened)"
        />
      </template>
    </BookingDetailModal>

    <DragRescheduleDialog
      v-if="dragMove && dragMove.phase !== 'done'"
      :move="dragMove"
      :can-open-form="canOpenForm"
      :opening-form="openingForm"
      @close="closeDragMove"
      @confirm="confirmDragMove"
      @open-form="openForm"
    />

    <CancelDialog
      v-if="cancelling"
      :booking-id="cancelling.id"
      :subject="cancelling.subject"
      @close="cancelling = null"
      @done="cancelDone"
      @failed="list.run"
    />
  </AppLayout>
</template>
