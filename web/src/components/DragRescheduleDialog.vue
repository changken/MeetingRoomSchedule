<script setup lang="ts">
// 拖拉 Booking 放開後的確認對話框。狀態在 useDragReschedule，放在行事曆外面，重新載入失敗時才不會跟著消失
import { useTemplateRef, watch } from 'vue'
import type { DragMove } from '../composables/useDragReschedule'
import { utcToTaipeiDate, utcToTaipeiTime } from '../lib/taipei'
import AppModal from './AppModal.vue'

const props = defineProps<{ move: DragMove; canOpenForm: boolean; openingForm: boolean }>()
const emit = defineEmits<{ close: []; confirm: []; 'open-form': [] }>()

const period = ({ start, end }: { start: string; end: string }) =>
  `${utcToTaipeiDate(start)} ${utcToTaipeiTime(start)}–${utcToTaipeiTime(end)}`

// 按過的按鈕會停用、消失，焦點跟著不見；移回對話框，Esc 才關得掉
const modal = useTemplateRef('modal')
watch(
  () => [props.move.phase, props.openingForm],
  () => modal.value?.focus(),
  { flush: 'post' },
)
</script>

<template>
  <AppModal ref="modal" :title="move.phase === 'failed' ? '改期沒有成功' : '確認改期'" @close="emit('close')">
    <dl class="row mb-0">
      <dt class="col-4">主題</dt>
      <dd class="col-8">{{ move.subject }}</dd>
      <dt class="col-4">會議室</dt>
      <dd class="col-8">{{ move.room.name }}</dd>
      <dt class="col-4">原時段</dt>
      <dd class="col-8"><span data-testid="move-from">{{ period(move.from) }}</span>（台北時間）</dd>
      <dt class="col-4">新時段</dt>
      <dd class="col-8"><span data-testid="move-to">{{ period(move.to) }}</span>（台北時間）</dd>
    </dl>
    <div v-if="move.error" class="alert alert-danger mt-3 mb-0" role="alert" data-testid="move-error">
      <div :class="{ 'fw-bold': move.conflict }">{{ move.error }}</div>
      <div v-if="move.conflict">
        {{ period(move.conflict) }}（台北時間）&emsp;{{ move.conflict.subject }}&emsp;預約人：{{ move.conflict.organizer.displayName }}
      </div>
    </div>
    <template #footer>
      <button type="button" class="btn btn-secondary" :disabled="move.phase === 'sending'" data-testid="move-cancel" @click="emit('close')">
        {{ move.phase === 'failed' ? '關閉' : '取消' }}
      </button>
      <button
        v-if="move.phase !== 'failed'"
        type="button"
        class="btn btn-primary"
        :disabled="move.phase === 'sending'"
        data-testid="move-confirm"
        @click="emit('confirm')"
      >
        {{ move.phase === 'sending' ? '送出中…' : '確認改期' }}
      </button>
      <button v-if="canOpenForm" type="button" class="btn btn-primary" :disabled="openingForm" data-testid="move-form" @click="emit('open-form')">
        開改期表單
      </button>
    </template>
  </AppModal>
</template>
