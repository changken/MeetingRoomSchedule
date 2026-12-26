import { computed, onUnmounted, ref, shallowRef } from 'vue'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { unwrap } from '../api/unwrap'
import { availableActions, type ActionAvailability } from '../lib/bookingActions'
import { currentTime } from '../lib/clock'
import { useRulesStore } from '../stores/rules'

type MyBooking = components['schemas']['GetMyBookingsResponse']

const NO_ACTIONS: ActionAvailability = { checkIn: false, reschedule: false, cancel: false }

// 點 Booking 開 Modal，以及報到、取消、改期的狀態：我的預約和會議室時程共用。
// items 是畫面手上的 Booking；reload 重新載入，畫面以後端的狀態為準；isOwn 決定哪些是自己的（只有自己的有 Organizer 動作）
export function useBookingActions<T extends { id: string; status: string; start: string }>(
  items: () => T[],
  reload: () => Promise<void>,
  isOwn: (booking: T) => boolean = () => true,
) {
  const rulesStore = useRulesStore()

  // 按鈕顯示條件要跟著時間走，所以開 Modal、載入後和定時都更新「現在」
  const now = ref(currentTime())
  const touch = () => {
    now.value = currentTime()
  }
  const timer = setInterval(touch, 30_000)
  onUnmounted(() => clearInterval(timer))

  const openId = ref<string | null>(null)
  const opened = computed(() => items().find((b) => b.id === openId.value) ?? null)
  const actionError = ref<string | null>(null)
  const busyId = ref<string | null>(null)

  function open(id: string) {
    touch()
    actionError.value = null
    openId.value = id
  }
  function close() {
    actionError.value = null
    openId.value = null
  }
  function fail(e: unknown) {
    actionError.value = e instanceof Error ? e.message : '發生未知錯誤'
  }

  function actionsFor(b: T): ActionAvailability {
    const rules = rulesStore.rules
    return rules && isOwn(b) ? availableActions(b, rules, now.value) : NO_ACTIONS
  }
  const openedHasAction = computed(() => !!opened.value && Object.values(actionsFor(opened.value)).some(Boolean))

  async function checkIn(b: T) {
    busyId.value = b.id
    actionError.value = null
    try {
      await unwrap(api.POST('/bookings/{id}/check-in', { params: { path: { id: b.id } } }))
    } catch (e) {
      fail(e)
    }
    // 重新載入完才解除停用，否則 Modal 裡還是舊狀態的按鈕能再按一次。reload 會自己接住錯誤
    await reload()
    busyId.value = null
  }

  const cancelling = shallowRef<T | null>(null)
  function startCancel(b: T) {
    close()
    cancelling.value = b
  }
  function cancelDone() {
    cancelling.value = null
    void reload()
  }

  const rescheduling = shallowRef<MyBooking | null>(null)
  function startReschedule(b: MyBooking) {
    close()
    rescheduling.value = b
  }
  function rescheduled() {
    rescheduling.value = null
    void reload()
  }

  return {
    now,
    touch,
    openId,
    opened,
    open,
    close,
    actionsFor,
    openedHasAction,
    actionError,
    fail,
    busyId,
    checkIn,
    cancelling,
    startCancel,
    cancelDone,
    rescheduling,
    startReschedule,
    rescheduled,
  }
}
