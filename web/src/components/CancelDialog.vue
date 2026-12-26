<script setup lang="ts">
// 取消預約的對話框：取消自己的預約（原因選填）和管理員在會議室時程取消別人的預約（原因必填）共用
import { computed, ref } from 'vue'
import { api } from '../api/client'
import { unwrap } from '../api/unwrap'
import AppModal from './AppModal.vue'

const props = defineProps<{ bookingId: string; subject: string; reasonRequired?: boolean }>()
// done：取消成功；failed：被後端擋下（錯誤已顯示在對話框裡，父層要重新載入以後端狀態為準）
const emit = defineEmits<{ close: []; done: []; failed: [] }>()

const reason = ref('')
const error = ref<string | null>(null)
const busy = ref(false)
const missingReason = computed(() => props.reasonRequired && reason.value.trim() === '')

async function confirm() {
  if (busy.value || missingReason.value) return
  busy.value = true
  error.value = null
  try {
    await unwrap(
      api.POST('/bookings/{id}/cancel', {
        params: { path: { id: props.bookingId } },
        body: { reason: reason.value.trim() || null },
      }),
    )
    emit('done')
  } catch (e) {
    // 過了報到截止才取消，後端回「預約已被釋放」，原樣顯示在對話框裡
    error.value = e instanceof Error ? e.message : '發生未知錯誤'
    emit('failed')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <AppModal title="取消預約" @close="emit('close')">
    <p>確定要取消「{{ subject }}」嗎？</p>
    <label class="form-label mb-0 w-100">
      {{ reasonRequired ? '原因（必填）' : '原因（選填）' }}
      <input v-model="reason" class="form-control" type="text" data-testid="cancel-reason" />
    </label>
    <div v-if="error" class="alert alert-danger mt-3 mb-0" role="alert" data-testid="cancel-error">{{ error }}</div>
    <template #footer>
      <button type="button" class="btn btn-secondary" @click="emit('close')">不取消</button>
      <button type="button" class="btn btn-danger" :disabled="busy || missingReason" data-testid="cancel-confirm" @click="confirm">確定取消</button>
    </template>
  </AppModal>
</template>
