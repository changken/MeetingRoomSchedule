<script setup lang="ts">
// Booking 的詳細內容。各畫面共同的欄位在這裡；額外欄位放預設 slot（dt／dd），操作按鈕放 footer slot。
import { statusLabel } from '../lib/calendar'
import { utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import AppModal from './AppModal.vue'

// start、end 是 API 的 UTC ISO 字串
defineProps<{ subject: string; roomName: string; start: string; end: string; status: string }>()
const emit = defineEmits<{ close: [] }>()
</script>

<template>
  <AppModal title="預約詳細內容" @close="emit('close')">
    <dl class="row mb-0">
      <dt class="col-4">主題</dt>
      <dd class="col-8">{{ subject }}</dd>
      <dt class="col-4">會議室</dt>
      <dd class="col-8">{{ roomName }}</dd>
      <dt class="col-4">時段</dt>
      <dd class="col-8">{{ utcToTaipeiDate(start) }} {{ utcToTaipeiTime(start) }}–{{ utcToTaipeiTime(end) }}（台北時間）</dd>
      <dt class="col-4">狀態</dt>
      <dd class="col-8">{{ statusLabel(status) }}</dd>
      <slot />
    </dl>
    <template v-if="$slots.footer" #footer><slot name="footer" /></template>
  </AppModal>
</template>
