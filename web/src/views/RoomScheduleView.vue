<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import BookingDetailModal from '../components/BookingDetailModal.vue'
import CalendarToolbar from '../components/CalendarToolbar.vue'
import CancelDialog from '../components/CancelDialog.vue'
import WeekCalendar from '../components/WeekCalendar.vue'
import { useAsync } from '../composables/useAsync'
import { useCalendarQuery } from '../composables/useCalendarQuery'
import { canCancel } from '../lib/bookingActions'
import { bookingEvent, canSelect, weekRange } from '../lib/calendar'
import { currentTime } from '../lib/clock'
import { utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'
import { useSessionStore } from '../stores/session'

const session = useSessionStore()
const rulesStore = useRulesStore()
const route = useRoute()
const router = useRouter()
const { date, mode, setQuery } = useCalendarQuery()

// 離開這一頁時路由參數已經沒有了，維持原值，避免多打一次請求
const roomId = computed<string>((previous) =>
  route.name === 'room-schedule' ? String(route.params.id) : (previous ?? ''),
)
const week = computed(() => weekRange(date.value))

type ScheduleItem = components['schemas']['GetRoomScheduleScheduleItem']

const now = ref(currentTime())

const schedule = useAsync(async () => {
  const [rooms, items] = await Promise.all([
    unwrap(api.GET('/rooms')),
    unwrap(
      api.GET('/rooms/{id}/schedule', {
        params: { path: { id: roomId.value }, query: week.value },
      }),
    ),
    // 週格線的時間軸、開放星期和時區都來自規則
    rulesStore.load(),
  ])
  now.value = currentTime()
  return { room: rooms.find((r) => r.id === roomId.value) ?? null, items }
})

// 換週或換會議室才重新載入；切換檢視模式、同一週內換日期不用
watch([roomId, () => week.value.from], () => void schedule.run(), { immediate: true })

const items = computed(() => schedule.data.value?.items ?? [])
const events = computed(() =>
  items.value.map((item) =>
    bookingEvent({
      id: item.id,
      subject: item.subject,
      status: item.status,
      start: item.period.start,
      end: item.period.end,
      mine: item.organizer.id === session.me?.id,
    }),
  ),
)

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

const openId = ref<string | null>(null)
const opened = computed(() => items.value.find((item) => item.id === openId.value) ?? null)
function open(id: string) {
  now.value = currentTime()
  openId.value = id
}

// 管理員可以取消別人的已預約。過了報到截止、排程還沒釋放的那段時間，按鈕留著但停用，不再打後端
function showAdminCancel(item: ScheduleItem): boolean {
  return session.me?.role === 'admin' && item.organizer.id !== session.me.id && item.status === 'confirmed'
}
function cancelDisabled(item: ScheduleItem): boolean {
  const rules = rulesStore.rules
  return !rules || !canCancel({ status: item.status, start: item.period.start }, rules, now.value)
}

const cancelling = ref<ScheduleItem | null>(null)
function startCancel(item: ScheduleItem) {
  openId.value = null
  cancelling.value = item
}
function cancelDone() {
  cancelling.value = null
  void schedule.run()
}
</script>

<template>
  <AppLayout>
    <RouterLink :to="{ name: 'room-search' }" class="small">← 回到找會議室</RouterLink>
    <h1 class="h3 my-2">{{ schedule.data.value?.room?.name ?? '會議室時程' }}</h1>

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
    />

    <BookingDetailModal
      v-if="opened"
      :subject="opened.subject"
      :room-name="schedule.data.value?.room?.name ?? ''"
      :start="opened.period.start"
      :end="opened.period.end"
      :status="opened.status"
      @close="openId = null"
    >
      <dt class="col-4">預約人</dt>
      <dd class="col-8">{{ opened.organizer.displayName }}</dd>
      <template v-if="showAdminCancel(opened)" #footer>
        <button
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
      reason-required
      @close="cancelling = null"
      @done="cancelDone"
      @failed="schedule.run()"
    />
  </AppLayout>
</template>
