import { computed, onUnmounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { api } from '../api/client'
import type { components } from '../api/schema'
import { ApiError, unwrap } from '../api/unwrap'
import { conflictingBookingOf, type ConflictingBooking } from '../lib/conflict'

type MyBooking = components['schemas']['GetMyBookingsResponse']

interface DraggableBooking {
  id: string
  subject: string
  start: string
  end: string
}

export interface DragMove {
  id: string
  subject: string
  room: { id: string; name: string }
  from: { start: string; end: string }
  to: { start: string; end: string }
  // confirm：等待確認；sending：送出中；done：已成功，等重新載入；failed：被拒絕，對話框留著顯示原因
  phase: 'confirm' | 'sending' | 'done' | 'failed'
  error: string | null
  // 409 重疊時擋住的 Booking
  conflict: ConflictingBooking | null
  // 被拒絕後重新載入完了沒；還沒有就不知道這筆現在能不能改期
  reloaded: boolean
}

const messageOf = (e: unknown) => (e instanceof Error ? e.message : '發生未知錯誤')

// 在週檢視拖拉既有 Booking 改期（ADR 0007 補充）：我的預約和會議室時程共用。
// 等待中的新時段記在這裡、由 place 蓋到事件上，不靠 FullCalendar 內部的狀態，事件重算或重新載入都不會讓方塊跳走。
export function useDragReschedule<T extends DraggableBooking>(options: {
  items: () => T[]
  canDrag: (booking: T) => boolean
  roomOf: (booking: T) => { id: string; name: string }
  // 重新載入，畫面以後端的狀態為準；會自己接住錯誤
  reload: () => Promise<void>
  // 改期表單要的完整資料（含預計人數）；找不到回 null
  findMine: (booking: T) => Promise<MyBooking | null>
  openForm: (booking: MyBooking) => void
}) {
  const move = ref<DragMove | null>(null)

  // canDrag 跟著「現在」走。先收斂成字串，可拖的 Booking 真的變了才重算事件，不會每次更新「現在」都重建
  const draggableIds = computed(() =>
    options
      .items()
      .filter(options.canDrag)
      .map((b) => b.id)
      .join(),
  )
  const draggable = computed(() => new Set(draggableIds.value.split(',')))

  /** 給行事曆畫的樣子：能不能拖，以及等待確認或送出中的新時段。 */
  function place(b: T): T & { draggable: boolean } {
    const moved = move.value?.id === b.id && move.value.phase !== 'failed' ? move.value.to : null
    // 成功後、重新載入回來前手上還是舊時段，先不給拖
    return { ...b, ...moved, draggable: move.value?.phase !== 'done' && draggable.value.has(b.id) }
  }

  function start(id: string, newStart: Date, newEnd: Date) {
    const b = options.items().find((x) => x.id === id)
    if (!b) return
    // 換週或重新載入失敗時 items 會變，對話框要的資料放開當下就記下來
    move.value = {
      id,
      subject: b.subject,
      room: options.roomOf(b),
      from: { start: b.start, end: b.end },
      to: { start: newStart.toISOString(), end: newEnd.toISOString() },
      phase: 'confirm',
      error: null,
      conflict: null,
      reloaded: false,
    }
  }

  function close() {
    if (move.value?.phase !== 'sending') move.value = null
  }

  let unmounted = false
  onUnmounted(() => (unmounted = true))

  async function confirm() {
    const current = move.value
    if (current?.phase !== 'confirm') return
    current.phase = 'sending'
    let failure: Pick<DragMove, 'error' | 'conflict'> | null = null
    try {
      await unwrap(
        api.POST('/bookings/{id}/reschedule', {
          params: { path: { id: current.id } },
          // 不帶預計人數，後端沿用原值
          body: { roomId: current.room.id, ...current.to, expectedAttendees: null },
        }),
      )
    } catch (e) {
      failure = { error: messageOf(e), conflict: e instanceof ApiError ? conflictingBookingOf(e.problem) : null }
    }
    // 送出中換頁時 move 已經收掉，不再跳出對話框；還在行事曆畫面就重新載入
    if (unmounted) return
    Object.assign(current, failure)
    current.phase = failure ? 'failed' : 'done'
    await options.reload()
    current.reloaded = true
    if (current.phase === 'done' && move.value === current) move.value = null
  }

  // 被拒絕、重新載入後仍符合改期條件的那一筆，才能接著開改期表單
  const retryable = computed(() => {
    const current = move.value
    if (current?.phase !== 'failed' || !current.reloaded) return null
    return options.items().find((b) => b.id === current.id && options.canDrag(b)) ?? null
  })
  const canOpenForm = computed(() => retryable.value !== null)
  const openingForm = ref(false)

  /** 開改期表單，帶入剛拖的時段，其餘是現值。 */
  async function openForm() {
    const current = move.value
    if (!current || !retryable.value || openingForm.value) return
    openingForm.value = true
    try {
      const found = await options.findMine(retryable.value)
      // 等待期間使用者關掉了對話框就不跳表單
      if (move.value !== current) return
      if (found) {
        move.value = null
        options.openForm({ ...found, ...current.to })
      } else {
        Object.assign(current, { error: '找不到這筆預約，已重新載入', conflict: null })
        await options.reload()
      }
    } catch (e) {
      Object.assign(current, { error: messageOf(e), conflict: null })
    } finally {
      openingForm.value = false
    }
  }

  // 換週、換模式、換路由都收掉，送出中也一樣（請求不取消）
  const route = useRoute()
  watch(
    () => route.fullPath,
    () => (move.value = null),
  )

  // 對話框要顯示的；成功後就關閉
  const dialog = computed(() => (move.value?.phase === 'done' ? null : move.value))

  return { dialog, place, start, close, confirm, canOpenForm, openingForm, openForm }
}
