<script setup lang="ts">
// Bootstrap 5.3 Modal 的標記與樣式，開關交給 Vue（v-if），不載入 Bootstrap 的 JS。
// 其他票的對話框也用這個元件。
import { onMounted, useTemplateRef } from 'vue'

defineProps<{ title: string }>()
const emit = defineEmits<{ close: [] }>()

// 焦點不在對話框裡就收不到 Esc，所以開啟時移進來
const root = useTemplateRef('root')
const focus = () => root.value?.focus()
onMounted(focus)
defineExpose({ focus })
</script>

<template>
  <div
    ref="root"
    class="modal d-block"
    tabindex="-1"
    role="dialog"
    aria-modal="true"
    data-testid="modal"
    @keydown.esc="emit('close')"
    @click.self="emit('close')"
  >
    <div class="modal-dialog">
      <div class="modal-content">
        <div class="modal-header">
          <h2 class="modal-title h5">{{ title }}</h2>
          <button type="button" class="btn-close" aria-label="關閉" data-testid="modal-close" @click="emit('close')"></button>
        </div>
        <div class="modal-body"><slot /></div>
        <div v-if="$slots.footer" class="modal-footer"><slot name="footer" /></div>
      </div>
    </div>
  </div>
  <div class="modal-backdrop show"></div>
</template>
