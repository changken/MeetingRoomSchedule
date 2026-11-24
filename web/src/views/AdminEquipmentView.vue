<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import AppModal from '../components/AppModal.vue'
import { useAsync } from '../composables/useAsync'

type Equipment = components['schemas']['ListEquipmentResponse']

const list = useAsync(() => unwrap(api.GET('/equipment')))

// 刪除被擋下（還有會議室在用）時，直接顯示後端的 detail
const actionError = ref<string | null>(null)
const busyId = ref<string | null>(null)

// 刪除前先確認，避免誤刪
const deleting = ref<Equipment | null>(null)

async function remove(e: Equipment) {
  deleting.value = null
  busyId.value = e.id
  actionError.value = null
  try {
    await unwrap(api.DELETE('/equipment/{id}', { params: { path: { id: e.id } } }))
  } catch (err) {
    actionError.value = err instanceof Error ? err.message : '發生未知錯誤'
  } finally {
    busyId.value = null
  }
  await list.run()
}

// 建立與修改共用一個對話框：editing 為 null 代表建立（代碼建立後不能改）
const formOpen = ref(false)
const editing = ref<Equipment | null>(null)
const code = ref('')
const name = ref('')
const formError = ref<string | null>(null)
const formBusy = ref(false)

function openForm(e: Equipment | null) {
  editing.value = e
  code.value = e?.code ?? ''
  name.value = e?.name ?? ''
  formError.value = null
  formOpen.value = true
}

async function submitForm() {
  if (formBusy.value) return
  formBusy.value = true
  formError.value = null
  try {
    await unwrap(
      editing.value
        ? api.PUT('/equipment/{id}', { params: { path: { id: editing.value.id } }, body: { name: name.value.trim() } })
        : api.POST('/equipment', { body: { code: code.value.trim(), name: name.value.trim() } }),
    )
    formOpen.value = false
  } catch (err) {
    formError.value = err instanceof Error ? err.message : '發生未知錯誤'
  } finally {
    formBusy.value = false
  }
  await list.run()
}

onMounted(list.run)
</script>

<template>
  <AppLayout>
    <div class="d-flex justify-content-between align-items-center mb-3">
      <h1 class="h3 mb-0">設備維護</h1>
      <button type="button" class="btn btn-primary btn-sm" data-testid="create-equipment" @click="openForm(null)">新增設備</button>
    </div>
    <div v-if="actionError" class="alert alert-danger" role="alert" data-testid="action-error">{{ actionError }}</div>
    <AsyncState
      :loading="list.loading.value"
      :error="list.error.value"
      :empty="!!list.data.value && list.data.value.length === 0"
      empty-text="還沒有設備"
      @retry="list.run"
    >
      <ul v-if="list.data.value" class="list-group">
        <li v-for="e in list.data.value" :key="e.id" class="list-group-item d-flex flex-wrap justify-content-between gap-2" data-testid="equipment">
          <div>
            <span class="fw-bold">{{ e.name }}</span>
            <span class="small text-body-secondary ms-2">{{ e.code }}</span>
          </div>
          <div class="d-flex gap-1">
            <button type="button" class="btn btn-outline-primary btn-sm" data-testid="edit" @click="openForm(e)">修改</button>
            <button type="button" class="btn btn-outline-danger btn-sm" :disabled="busyId === e.id" data-testid="delete" @click="deleting = e">刪除</button>
          </div>
        </li>
      </ul>
    </AsyncState>

    <AppModal v-if="deleting" title="刪除設備" @close="deleting = null">
      <p class="mb-0">確定要刪除「{{ deleting.name }}」嗎？</p>
      <template #footer>
        <button type="button" class="btn btn-secondary" @click="deleting = null">不刪除</button>
        <button type="button" class="btn btn-danger" data-testid="delete-confirm" @click="remove(deleting)">確定刪除</button>
      </template>
    </AppModal>

    <AppModal v-if="formOpen" :title="editing ? '修改設備' : '新增設備'" @close="formOpen = false">
      <label class="form-label w-100">
        代碼
        <input v-model="code" class="form-control" type="text" :disabled="!!editing" data-testid="equipment-code" />
      </label>
      <label class="form-label w-100 mb-0">
        名稱
        <input v-model="name" class="form-control" type="text" data-testid="equipment-name" />
      </label>
      <div v-if="formError" class="alert alert-danger mt-3 mb-0" role="alert" data-testid="form-error">{{ formError }}</div>
      <template #footer>
        <button type="button" class="btn btn-secondary" @click="formOpen = false">取消</button>
        <button type="button" class="btn btn-primary" :disabled="formBusy" data-testid="form-submit" @click="submitForm">儲存</button>
      </template>
    </AppModal>
  </AppLayout>
</template>
