<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api } from '../api/client'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import PeriodPicker, { type PeriodValue } from '../components/PeriodPicker.vue'
import { useAsync } from '../composables/useAsync'
import { parseSearchQuery, toSearchQuery } from '../lib/searchQuery'
import { isOpenDay } from '../lib/slots'
import { currentTime } from '../lib/clock'
import { taipeiToUtcIso, utcToTaipeiDate } from '../lib/taipei'
import { useRulesStore } from '../stores/rules'

interface RoomRow {
  id: string
  name: string
  capacity: number | string
  isActive?: boolean
  equipment: { code: string; name: string }[]
}

const rulesStore = useRulesStore()
const route = useRoute()
const router = useRouter()

const period = ref<PeriodValue>({ date: utcToTaipeiDate(currentTime()), start: '', end: '' })
const attendees = ref(1)
const selectedEquipment = ref<string[]>([])

// 頁面需要的資料：規則、設備清單、全部會議室
const setup = useAsync(async () => {
  const [rules, equipment, rooms] = await Promise.all([
    rulesStore.load(),
    unwrap(api.GET('/equipment')),
    unwrap(api.GET('/rooms')),
  ])
  return { rules, equipment, rooms }
})

// 找空房的結果；還沒搜尋過時畫面顯示全部會議室
const search = useAsync(async () => {
  const query = {
    start: taipeiToUtcIso(period.value.date, period.value.start),
    end: taipeiToUtcIso(period.value.date, period.value.end),
    attendees: attendees.value,
    equipment: selectedEquipment.value,
  }
  const rooms = await unwrap(api.GET('/rooms/available', { params: { query } }))
  return rooms.map((r): RoomRow => ({ ...r, equipment: r.equipments }))
})
const searched = ref(false)

const rules = computed(() => setup.data.value?.rules ?? null)
const canSearch = computed(
  () =>
    !!rules.value &&
    !!period.value.date &&
    !!period.value.start &&
    !!period.value.end &&
    isOpenDay(rules.value, period.value.date) &&
    attendees.value > 0,
)

async function submit() {
  searched.value = true
  // 搜尋條件寫進網址：重新整理、上一頁、分享連結都還在
  void router.replace({
    query: toSearchQuery({ ...period.value, attendees: attendees.value, equipment: selectedEquipment.value }),
  })
  await search.run()
}

// 進頁面時從網址還原條件；網址上的值不可信，不合法的會被忽略。條件齊全就直接搜尋
async function init() {
  await setup.run()
  if (!setup.data.value) return
  const state = parseSearchQuery(
    route.query,
    setup.data.value.rules,
    setup.data.value.equipment.map((e) => e.code),
    utcToTaipeiDate(currentTime()),
  )
  period.value = { date: state.date, start: state.start, end: state.end }
  attendees.value = state.attendees
  selectedEquipment.value = state.equipment
  if (canSearch.value) await submit()
}

const listRooms = computed<RoomRow[]>(() =>
  searched.value ? (search.data.value ?? []) : (setup.data.value?.rooms ?? []),
)
const listState = computed(() =>
  searched.value
    ? { loading: search.loading.value, error: search.error.value, retry: search.run }
    : { loading: false, error: null, retry: init },
)

// 從結果進預約表單時，帶入已選的會議室和時段，不用重填
function bookingQuery(roomId: string) {
  return {
    roomId,
    date: period.value.date,
    ...(period.value.start && period.value.end ? { start: period.value.start, end: period.value.end } : {}),
    attendees: String(attendees.value),
  }
}

onMounted(init)
</script>

<template>
  <AppLayout>
    <h1 class="h3 mb-3">找會議室</h1>

    <AsyncState
      :loading="setup.loading.value"
      :error="setup.error.value"
      :empty="false"
      empty-text=""
      @retry="init"
    >
      <template v-if="rules && setup.data.value">
        <form class="card card-body vstack gap-3 mb-4" @submit.prevent="submit">
          <PeriodPicker v-model="period" :rules="rules" />
          <div class="row g-2">
            <div class="col-12 col-md-4">
              <label class="form-label mb-0">
                預計人數
                <input
                  v-model.number="attendees"
                  class="form-control"
                  type="number"
                  min="1"
                  required
                  data-testid="attendees"
                />
              </label>
            </div>
            <div class="col-12 col-md-8">
              <div class="form-label mb-0">設備</div>
              <div class="d-flex flex-wrap gap-3">
                <div v-for="e in setup.data.value.equipment" :key="e.code" class="form-check">
                  <input
                    :id="`eq-${e.code}`"
                    v-model="selectedEquipment"
                    class="form-check-input"
                    type="checkbox"
                    :value="e.code"
                  />
                  <label class="form-check-label" :for="`eq-${e.code}`">{{ e.name }}</label>
                </div>
              </div>
            </div>
          </div>
          <div>
            <button
              type="submit"
              class="btn btn-primary"
              :disabled="!canSearch || search.loading.value"
              data-testid="search"
            >
              找空房
            </button>
          </div>
        </form>

        <h2 class="h5">{{ searched ? '可預約的會議室' : '全部會議室' }}</h2>
        <AsyncState
          :loading="listState.loading"
          :error="listState.error"
          :empty="listRooms.length === 0"
          :empty-text="searched ? '這個時段沒有符合條件的會議室' : '目前沒有會議室'"
          @retry="listState.retry"
        >
          <ul class="list-group" data-testid="room-list">
            <li
              v-for="room in listRooms"
              :key="room.id"
              class="list-group-item d-flex flex-wrap justify-content-between align-items-center gap-2"
            >
              <div>
                <strong>{{ room.name }}</strong>
                <span v-if="room.isActive === false" class="badge text-bg-secondary ms-2">已停用</span>
                <div class="text-body-secondary small">
                  容量 {{ room.capacity }} 人
                  <span v-for="e in room.equipment" :key="e.code" class="badge text-bg-light border ms-1">{{
                    e.name
                  }}</span>
                </div>
              </div>
              <div class="d-flex gap-2">
                <RouterLink
                  class="btn btn-outline-secondary btn-sm"
                  :to="{ name: 'room-schedule', params: { id: room.id }, query: { date: period.date } }"
                >
                  看時程
                </RouterLink>
                <RouterLink
                  v-if="room.isActive !== false"
                  class="btn btn-primary btn-sm"
                  :to="{ name: 'booking-new', query: bookingQuery(room.id) }"
                  data-testid="book"
                >
                  預約
                </RouterLink>
              </div>
            </li>
          </ul>
        </AsyncState>
      </template>
    </AsyncState>
  </AppLayout>
</template>
