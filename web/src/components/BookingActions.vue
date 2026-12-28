<script setup lang="ts">
// Organizer 對自己預約能做的動作按鈕，清單列和兩個畫面的詳細內容 Modal 共用；要不要顯示由 bookingActions 決定
import type { ActionAvailability } from '../lib/bookingActions'

defineProps<{ actions: ActionAvailability; busy: boolean }>()
const emit = defineEmits<{ checkIn: []; reschedule: []; cancel: [] }>()
</script>

<template>
  <button v-if="actions.checkIn" type="button" class="btn btn-success btn-sm" :disabled="busy" data-testid="check-in" @click="emit('checkIn')">報到</button>
  <button v-if="actions.reschedule" type="button" class="btn btn-outline-primary btn-sm" data-testid="reschedule" @click="emit('reschedule')">改期</button>
  <button v-if="actions.cancel" type="button" class="btn btn-outline-danger btn-sm" data-testid="cancel" @click="emit('cancel')">取消</button>
</template>
