<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import CancelDialog from '../components/CancelDialog.vue'
import { useAsync } from '../composables/useAsync'
import { canCancel } from '../lib/bookingActions'
import { currentTime } from '../lib/clock'
import { addDays, utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'
import { useSessionStore } from '../stores/session'

const session = useSessionStore()
const rulesStore = useRulesStore()
const route = useRoute()
const router = useRouter()

const roomId = computed(() => String(route.params.id))
const date = ref(
  typeof route.query.date === 'string' && route.query.date ? route.query.date : utcToTaipeiDate(currentTime()),
)

const statusLabel: Record<string, string> = { confirmed: '已預約', checked_in: '已報到' }

const schedule = useAsync(async () => {
  // 規則參數只有管理員的取消按鈕要用（判斷報到截止前），員工不必多打一個請求
  const [rooms, items, rules] = await Promise.all([
    unwrap(api.GET('/rooms')),
    // API 收半開區間 [from, to)，看單日就是 [date, date+1)
    unwrap(
      api.GET('/rooms/{id}/schedule', {
        params: { path: { id: roomId.value }, query: { from: date.value, to: addDays(date.value, 1) } },
      }),
    ),
    session.me?.role === 'admin' ? rulesStore.load() : Promise.resolve(null),
  ])
  now.value = currentTime()
  return { room: rooms.find((r) => r.id === roomId.value) ?? null, items, rules }
})

type ScheduleItem = components['schemas']['GetRoomScheduleScheduleItem']

// 管理員可以取消別人的已預約。過了報到截止、排程還沒釋放的那段時間，按鈕留著但停用，不再打後端
const now = ref(currentTime())
function showAdminCancel(item: ScheduleItem): boolean {
  return session.me?.role === 'admin' && item.organizer.id !== session.me.id && item.status === 'confirmed'
}
function cancelDisabled(item: ScheduleItem): boolean {
  const rules = schedule.data.value?.rules
  return !rules || !canCancel({ status: item.status, start: item.period.start }, rules, now.value)
}
const cancelling = ref<ScheduleItem | null>(null)

function cancelDone() {
  cancelling.value = null
  void schedule.run()
}

// 日期改了就重新載入，並把日期寫回網址，重新整理或分享連結都不會掉
watch(
  date,
  (value) => {
    if (value) {
      void router.replace({ query: { ...route.query, date: value } })
      void schedule.run()
    }
  },
  { immediate: true },
)
</script>

<template>
  <AppLayout>
    <RouterLink :to="{ name: 'room-search' }" class="small">← 回到找會議室</RouterLink>
    <h1 class="h3 my-2">{{ schedule.data.value?.room?.name ?? '會議室時程' }}</h1>

    <label class="form-label">
      日期（台北時間）
      <input v-model="date" class="form-control" type="date" data-testid="schedule-date" />
    </label>

    <AsyncState
      :loading="schedule.loading.value"
      :error="schedule.error.value"
      :empty="!!schedule.data.value && schedule.data.value.items.length === 0"
      empty-text="這一天沒有預約"
      @retry="schedule.run"
    >
      <ul v-if="schedule.data.value" class="list-group" data-testid="schedule-list">
        <li v-for="item in schedule.data.value.items" :key="item.id" class="list-group-item">
          <div class="d-flex flex-wrap justify-content-between gap-2">
            <strong>{{ utcToTaipeiTime(item.period.start) }}–{{ utcToTaipeiTime(item.period.end) }}</strong>
            <span class="badge text-bg-secondary align-self-start">{{
              statusLabel[item.status] ?? item.status
            }}</span>
          </div>
          <div>{{ item.subject }}</div>
          <div class="text-body-secondary small">預約人：{{ item.organizer.displayName }}</div>
          <button
            v-if="showAdminCancel(item)"
            type="button"
            class="btn btn-outline-danger btn-sm mt-2"
            :disabled="cancelDisabled(item)"
            :title="cancelDisabled(item) ? '已過報到截止，預約即將被釋放' : undefined"
            data-testid="admin-cancel"
            @click="cancelling = item"
          >
            取消預約
          </button>
        </li>
      </ul>
    </AsyncState>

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
