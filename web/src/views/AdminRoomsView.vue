<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import AppLayout from '../components/AppLayout.vue'
import AsyncState from '../components/AsyncState.vue'
import AppModal from '../components/AppModal.vue'
import { useAsync } from '../composables/useAsync'

type Room = components['schemas']['GetRoomsResponse']

// GET /rooms 連停用的會議室也會回，列表直接用它
const list = useAsync(async () => {
  const [rooms, equipment] = await Promise.all([unwrap(api.GET('/rooms')), unwrap(api.GET('/equipment'))])
  return { rooms, equipment }
})

// 列表上的動作（停用、啟用）被擋下時，直接顯示後端的 detail
const actionError = ref<string | null>(null)
const busyId = ref<string | null>(null)

async function toggleActive(room: Room) {
  busyId.value = room.id
  actionError.value = null
  try {
    await unwrap(
      room.isActive
        ? api.POST('/rooms/{id}/deactivate', { params: { path: { id: room.id } } })
        : api.POST('/rooms/{id}/activate', { params: { path: { id: room.id } } }),
    )
  } catch (e) {
    actionError.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    busyId.value = null
  }
  await list.run()
}

// 建立與修改共用一個對話框：editing 為 null 代表建立
const formOpen = ref(false)
const editing = ref<Room | null>(null)
const name = ref('')
const capacity = ref<number | null>(null)
const formError = ref<string | null>(null)
const formBusy = ref(false)
// 容量要是正整數；留空時不送出，避免送 0 給後端
const capacityInvalid = computed(() => !Number.isInteger(capacity.value) || (capacity.value ?? 0) < 1)

function openForm(room: Room | null) {
  editing.value = room
  name.value = room?.name ?? ''
  capacity.value = room ? Number(room.capacity) : null
  formError.value = null
  formOpen.value = true
}

async function submitForm() {
  if (formBusy.value) return
  formBusy.value = true
  formError.value = null
  const body = { name: name.value.trim(), capacity: Number(capacity.value) }
  try {
    await unwrap(
      editing.value
        ? api.PUT('/rooms/{id}', { params: { path: { id: editing.value.id } }, body })
        : api.POST('/rooms', { body }),
    )
    formOpen.value = false
  } catch (e) {
    formError.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    formBusy.value = false
  }
  await list.run()
}

// 設定設備：勾選要放進這間會議室的設備
const equipmentRoom = ref<Room | null>(null)
const selectedCodes = ref<string[]>([])
const equipmentError = ref<string | null>(null)
const equipmentBusy = ref(false)

function openEquipment(room: Room) {
  equipmentRoom.value = room
  selectedCodes.value = room.equipment.map((e) => e.code)
  equipmentError.value = null
}

async function submitEquipment() {
  if (!equipmentRoom.value || equipmentBusy.value) return
  equipmentBusy.value = true
  equipmentError.value = null
  let ok = false
  try {
    await unwrap(
      api.PUT('/rooms/{id}/equipment', {
        params: { path: { id: equipmentRoom.value.id } },
        body: { codes: selectedCodes.value },
      }),
    )
    ok = true
  } catch (e) {
    equipmentError.value = e instanceof Error ? e.message : '發生未知錯誤'
  } finally {
    equipmentBusy.value = false
  }
  if (ok) equipmentRoom.value = null
  await list.run()
}

onMounted(list.run)
</script>

<template>
  <AppLayout>
    <div class="d-flex justify-content-between align-items-center mb-3">
      <h1 class="h3 mb-0">會議室維護</h1>
      <button type="button" class="btn btn-primary btn-sm" data-testid="create-room" @click="openForm(null)">新增會議室</button>
    </div>
    <div v-if="actionError" class="alert alert-danger" role="alert" data-testid="action-error">{{ actionError }}</div>
    <AsyncState
      :loading="list.loading.value"
      :error="list.error.value"
      :empty="!!list.data.value && list.data.value.rooms.length === 0"
      empty-text="還沒有會議室"
      @retry="list.run"
    >
      <ul v-if="list.data.value" class="list-group">
        <li v-for="r in list.data.value.rooms" :key="r.id" class="list-group-item" data-testid="room">
          <div class="d-flex flex-wrap justify-content-between gap-2">
            <div>
              <span class="fw-bold">{{ r.name }}</span>
              <span v-if="!r.isActive" class="badge text-bg-warning ms-2" data-testid="inactive">已停用</span>
              <div class="small text-body-secondary">容量 {{ r.capacity }} 人&emsp;設備：{{ r.equipment.map((e) => e.name).join('、') || '無' }}</div>
            </div>
            <div class="d-flex gap-1 align-self-start">
              <button type="button" class="btn btn-outline-primary btn-sm" data-testid="edit" @click="openForm(r)">修改</button>
              <button type="button" class="btn btn-outline-primary btn-sm" data-testid="equipment" @click="openEquipment(r)">設定設備</button>
              <button
                type="button"
                class="btn btn-sm"
                :class="r.isActive ? 'btn-outline-danger' : 'btn-outline-success'"
                :disabled="busyId === r.id"
                data-testid="toggle-active"
                @click="toggleActive(r)"
              >
                {{ r.isActive ? '停用' : '啟用' }}
              </button>
            </div>
          </div>
        </li>
      </ul>
    </AsyncState>

    <AppModal v-if="formOpen" :title="editing ? '修改會議室' : '新增會議室'" @close="formOpen = false">
      <label class="form-label w-100">
        名稱
        <input v-model="name" class="form-control" type="text" data-testid="room-name" />
      </label>
      <label class="form-label w-100 mb-0">
        容量（人）
        <input v-model.number="capacity" class="form-control" type="number" min="1" data-testid="room-capacity" />
      </label>
      <div v-if="formError" class="alert alert-danger mt-3 mb-0" role="alert" data-testid="form-error">{{ formError }}</div>
      <template #footer>
        <button type="button" class="btn btn-secondary" @click="formOpen = false">取消</button>
        <button type="button" class="btn btn-primary" :disabled="formBusy || capacityInvalid" data-testid="form-submit" @click="submitForm">儲存</button>
      </template>
    </AppModal>

    <AppModal v-if="equipmentRoom" :title="`設定設備：${equipmentRoom.name}`" @close="equipmentRoom = null">
      <p v-if="!list.data.value?.equipment.length" class="text-body-secondary mb-0">還沒有設備，請先到設備維護頁建立。</p>
      <div v-for="e in list.data.value?.equipment" :key="e.id" class="form-check">
        <input :id="`eq-${e.id}`" v-model="selectedCodes" class="form-check-input" type="checkbox" :value="e.code" data-testid="equipment-option" />
        <label class="form-check-label" :for="`eq-${e.id}`">{{ e.name }}</label>
      </div>
      <div v-if="equipmentError" class="alert alert-danger mt-3 mb-0" role="alert" data-testid="equipment-error">{{ equipmentError }}</div>
      <template #footer>
        <button type="button" class="btn btn-secondary" @click="equipmentRoom = null">取消</button>
        <button type="button" class="btn btn-primary" :disabled="equipmentBusy" data-testid="equipment-submit" @click="submitEquipment">儲存</button>
      </template>
    </AppModal>
  </AppLayout>
</template>
