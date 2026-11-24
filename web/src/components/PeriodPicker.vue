<script setup lang="ts">
import { computed, watch } from 'vue'
import { endOptions, isOpenDay, startOptions, type BookingRules } from '../lib/slots'
import { currentTime } from '../lib/clock'
import { taipeiToUtcIso, utcToTaipeiDate } from '../lib/taipei'

export interface PeriodValue {
  date: string
  start: string
  end: string
}

// 日期加開始、結束時間兩個下拉選單；選項由規則端點的數字產生。
// #59 建立預約、#60 改期會重用
// now 預設是現在，測試時可以指定。已經過去的日期和時間只是不讓選，擋下請求的仍是後端
const props = withDefaults(defineProps<{ rules: BookingRules; now?: Date }>(), { now: () => currentTime() })
const model = defineModel<PeriodValue>({ required: true })

const starts = computed(() => startOptions(props.rules))
const ends = computed(() => endOptions(props.rules, model.value.start))
const minDate = computed(() => utcToTaipeiDate(props.now))
const maxDate = computed(() => utcToTaipeiDate(new Date(props.now.getTime() + props.rules.bookingHorizonDays * 86_400_000)))
const isPast = (time: string) => !!model.value.date && new Date(taipeiToUtcIso(model.value.date, time)) <= props.now
const closedDay = computed(() => !!model.value.date && !isOpenDay(props.rules, model.value.date))

// 換到今天時，已經過去的開始時間要清掉，避免留著選不到的值
watch(
  () => model.value.date,
  () => {
    if (model.value.start && isPast(model.value.start)) {
      model.value = { ...model.value, start: '', end: '' }
    }
  },
)

// 開始時間改了之後，原本的結束時間不在選項內就換成第一個
watch(
  () => model.value.start,
  () => {
    if (model.value.end && !ends.value.includes(model.value.end)) {
      model.value = { ...model.value, end: ends.value[0] ?? '' }
    }
  },
)

function update(patch: Partial<PeriodValue>) {
  model.value = { ...model.value, ...patch }
}
</script>

<template>
  <div class="row g-2">
    <div class="col-12 col-md-4">
      <label class="form-label mb-0">
        日期（台北時間）
        <input
          class="form-control"
          type="date"
          data-testid="period-date"
          :value="model.date"
          :min="minDate"
          :max="maxDate"
          required
          @input="update({ date: ($event.target as HTMLInputElement).value })"
        />
      </label>
    </div>
    <div class="col-6 col-md-4">
      <label class="form-label mb-0">
        開始
        <select
          class="form-select"
          data-testid="period-start"
          :value="model.start"
          required
          @change="update({ start: ($event.target as HTMLSelectElement).value })"
        >
          <option value="" disabled>選擇</option>
          <option v-for="t in starts" :key="t" :value="t" :disabled="isPast(t)">{{ t }}</option>
        </select>
      </label>
    </div>
    <div class="col-6 col-md-4">
      <label class="form-label mb-0">
        結束
        <select
          class="form-select"
          data-testid="period-end"
          :value="model.end"
          required
          @change="update({ end: ($event.target as HTMLSelectElement).value })"
        >
          <option value="" disabled>選擇</option>
          <option v-for="t in ends" :key="t" :value="t">{{ t }}</option>
        </select>
      </label>
    </div>
    <div v-if="closedDay" class="col-12">
      <div class="form-text text-warning-emphasis" data-testid="closed-day-hint">
        這一天不開放預約，請改選其他日期
      </div>
    </div>
  </div>
</template>
