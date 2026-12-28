<script setup lang="ts">
import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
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
import { canCancel } from '../lib/bookingActions'
import { bookingEvent, canSelect, weekRange } from '../lib/calendar'
import { currentTime } from '../lib/clock'
import { addDays, utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'
import { useSessionStore } from '../stores/session'

const session = useSessionStore()
const rulesStore = useRulesStore()
const route = useRoute()
const router = useRouter()
const { date, mode, setQuery, whileActive } = useCalendarQuery()

// 離開這一頁時路由參數已經沒有了，維持原值，避免多打一次請求
const roomId = whileActive(() => String(route.params.id))
const week = computed(() => weekRange(date.value))

type ScheduleItem = components['schemas']['GetRoomScheduleScheduleItem']
type ScheduleBooking = Omit<ScheduleItem, 'period'> & { start: string; end: string; mine: boolean }

// Modal、報到、取消、改期的狀態和我的預約共用。items 和 schedule 在下面才宣告，這裡只在之後才會呼叫到
const {
  now,
  touch,
  openId,
  opened,
  open,
  close,
  actionsFor,
  openedHasAction,
  actionError,
  fail,
  busyId,
  checkIn,
  cancelling,
  startCancel,
  cancelDone,
  rescheduling,
  startReschedule,
  rescheduled,
} = useBookingActions<ScheduleBooking>(
  () => items.value,
  () => schedule.run(),
  (b) => b.mine,
)

const schedule = useAsync(async () => {
  const id = roomId.value
  const [rooms, items] = await Promise.all([
    unwrap(api.GET('/rooms')),
    unwrap(
      api.GET('/rooms/{id}/schedule', {
        params: { path: { id }, query: week.value },
      }),
    ),
    // 週格線的時間軸、開放星期和時區都來自規則
    rulesStore.load(),
  ])
  touch()
  return { roomId: id, room: rooms.find((r) => r.id === id) ?? null, items }
})

// 換週或換會議室才重新載入；切換檢視模式、同一週內換日期不用
watch([roomId, () => week.value.from], () => void schedule.run(), { immediate: true })

// 網址一變就收掉 Modal 和改期表單：改期撞期的「看這間會議室當天的時程」連到的就是這一頁，元件不會重掛。
// 那個連結多半是同一間、同一週，上面的 watch 不會觸發，要在這裡重新載入才看得到擋住的預約
watch(
  () => route.fullPath,
  () => {
    const wasRescheduling = rescheduling.value !== null
    close()
    rescheduling.value = null
    if (wasRescheduling && route.name === 'room-schedule') void schedule.run()
  },
)

// 時段攤平成和我的預約一樣的 start、end，動作判斷才能共用
const items = computed<ScheduleBooking[]>(() =>
  (schedule.data.value?.items ?? []).map(({ period, ...item }) => ({
    ...item,
    start: period.start,
    end: period.end,
    mine: item.organizer.id === session.me?.id,
  })),
)

const {
  dialog: dragMove,
  place,
  start: startDragMove,
  close: closeDragMove,
  confirm: confirmDragMove,
  canOpenForm,
  openingForm,
  openForm,
} = useDragReschedule<ScheduleBooking>({
  items: () => items.value,
  canDrag: (b) => mode.value === 'week' && actionsFor(b).reschedule,
  // 換會議室載入中，畫面上還是上一間的 Booking，所以不能用網址的 id
  roomOf: () => ({ id: schedule.data.value?.roomId ?? roomId.value, name: schedule.data.value?.room?.name ?? '' }),
  reload: () => schedule.run(),
  findMine,
  openForm: startReschedule,
})
const events = computed(() => items.value.map((b) => bookingEvent(place(b))))

// 拖拉空白時段只是幫忙帶值到建立預約，能不能預約仍由後端判斷
function selectAllow(start: Date, end: Date): boolean {
  return !!rulesStore.rules && canSelect(start, end, currentTime(), rulesStore.rules)
}
function book(start: Date, end: Date) {
  void router.push({
    name: 'booking-new',
    query: {
      roomId: roomId.value,
      date: utcToTaipeiDate(start),
      start: utcToTaipeiTime(start),
      end: utcToTaipeiTime(end),
    },
  })
}

// 時程回應沒有預計人數，要改期才向我的預約端點拿當天那一筆完整資料
async function findMine(b: ScheduleBooking) {
  const from = utcToTaipeiDate(b.start)
  const result = await unwrap(
    api.GET('/bookings/mine', { params: { query: { from, to: addDays(from, 1), page: 1, pageSize: 100 } } }),
  )
  return result.items?.find((x) => x.id === b.id) ?? null
}

async function reschedule(b: ScheduleBooking) {
  actionError.value = null
  try {
    const found = await findMine(b)
    // 等待期間使用者關掉了 Modal 就不跳表單
    if (openId.value !== b.id) return
    if (found) {
      startReschedule(found)
    } else {
      actionError.value = '找不到這筆預約，時程已重新載入'
      void schedule.run()
    }
  } catch (e) {
    if (openId.value === b.id) fail(e)
  }
}

// 管理員可以取消別人的已預約。過了報到截止、排程還沒釋放的那段時間，按鈕留著但停用，不再打後端
function showAdminCancel(b: ScheduleBooking): boolean {
  return session.me?.role === 'admin' && !b.mine && b.status === 'confirmed'
}
function cancelDisabled(b: ScheduleBooking): boolean {
  const rules = rulesStore.rules
  return !rules || !canCancel(b, rules, now.value)
}
</script>

<template>
  <AppLayout>
    <BookingReschedule
      v-if="rescheduling"
      :booking="rescheduling"
      back-label="回到會議室時程"
      @done="rescheduled"
      @cancel="rescheduling = null"
    />
    <template v-else>
      <RouterLink :to="{ name: 'room-search' }" class="small">← 回到找會議室</RouterLink>
      <h1 class="h3 my-2">{{ schedule.data.value?.room?.name ?? '會議室時程' }}</h1>

      <div v-if="actionError && !opened" class="alert alert-danger" role="alert" data-testid="action-error">{{ actionError }}</div>

      <CalendarToolbar
        :date="date"
        :mode="mode"
        @update:date="setQuery({ date: $event })"
        @update:mode="setQuery({ view: $event })"
      />

      <!-- 週格線不放進 AsyncState：載入中和沒有預約時都要能用。規則還沒到或載入失敗才換成狀態畫面 -->
      <AsyncState
        v-if="schedule.error.value || !rulesStore.rules"
        :loading="schedule.loading.value"
        :error="schedule.error.value"
        :empty="false"
        empty-text=""
        @retry="schedule.run"
      />
      <WeekCalendar
        v-else
        :date="date"
        :mode="mode"
        :rules="rulesStore.rules"
        :events="events"
        :loading="schedule.loading.value"
        :select-allow="selectAllow"
        @select="book"
        @open="open"
        @move="startDragMove"
      />

      <DragRescheduleDialog
        v-if="dragMove"
        :move="dragMove"
        :can-open-form="canOpenForm"
        :opening-form="openingForm"
        @close="closeDragMove"
        @confirm="confirmDragMove"
        @open-form="openForm"
      />

      <BookingDetailModal
        v-if="opened"
        :subject="opened.subject"
        :room-name="schedule.data.value?.room?.name ?? ''"
        :start="opened.start"
        :end="opened.end"
        :status="opened.status"
        :error="actionError"
        @close="close"
      >
        <dt class="col-4">預約人</dt>
        <dd class="col-8">{{ opened.organizer.displayName }}</dd>
        <template v-if="openedHasAction || showAdminCancel(opened)" #footer>
          <BookingActions
            v-if="openedHasAction"
            :actions="actionsFor(opened)"
            :busy="busyId === opened.id"
            @check-in="checkIn(opened)"
            @reschedule="reschedule(opened)"
            @cancel="startCancel(opened)"
          />
          <button
            v-else
            type="button"
            class="btn btn-outline-danger"
            :disabled="cancelDisabled(opened)"
            :title="cancelDisabled(opened) ? '已過報到截止，預約即將被釋放' : undefined"
            data-testid="admin-cancel"
            @click="startCancel(opened)"
          >
            取消預約
          </button>
        </template>
      </BookingDetailModal>

      <CancelDialog
        v-if="cancelling"
        :booking-id="cancelling.id"
        :subject="cancelling.subject"
        :reason-required="!cancelling.mine"
        @close="cancelling = null"
        @done="cancelDone"
        @failed="schedule.run()"
      />
    </template>
  </AppLayout>
</template>
