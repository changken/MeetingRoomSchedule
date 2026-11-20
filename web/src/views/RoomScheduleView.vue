<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api } from '../api/client'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import { useAsync } from '../composables/useAsync'
import { utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'

const route = useRoute()
const router = useRouter()

const roomId = computed(() => String(route.params.id))
const date = ref(
  typeof route.query.date === 'string' && route.query.date ? route.query.date : utcToTaipeiDate(new Date()),
)

const statusLabel: Record<string, string> = { confirmed: '已預約', checked_in: '已報到' }

const schedule = useAsync(async () => {
  const [rooms, items] = await Promise.all([
    unwrap(api.GET('/rooms')),
    unwrap(api.GET('/rooms/{id}/schedule', { params: { path: { id: roomId.value }, query: { date: date.value } } })),
  ])
  return { room: rooms.find((r) => r.id === roomId.value) ?? null, items }
})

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
        </li>
      </ul>
    </AsyncState>
  </AppLayout>
</template>
