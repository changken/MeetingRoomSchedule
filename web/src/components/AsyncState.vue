<script setup lang="ts">
// 載入中、錯誤（可重試）、沒有資料三種狀態各自獨立；都不是時顯示內容
defineProps<{ loading: boolean; error: string | null; empty: boolean; emptyText: string }>()
defineEmits<{ retry: [] }>()
</script>

<template>
  <div v-if="loading" class="text-center text-body-secondary py-4" data-testid="loading">
    <span class="spinner-border spinner-border-sm" aria-hidden="true"></span> 載入中…
  </div>
  <div v-else-if="error" class="alert alert-danger d-flex justify-content-between align-items-center" role="alert">
    <span>{{ error }}</span>
    <button type="button" class="btn btn-sm btn-outline-danger" data-testid="retry" @click="$emit('retry')">
      重試
    </button>
  </div>
  <div v-else-if="empty" class="text-center text-body-secondary py-4" data-testid="empty">{{ emptyText }}</div>
  <slot v-else />
</template>
