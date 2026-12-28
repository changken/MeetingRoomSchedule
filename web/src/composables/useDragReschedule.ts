import { computed, onUnmounted, ref, watch } from 'vue'
import { useRoute } from 'vue-router'
import { api } from '../api/client'
import { unwrap } from '../api/unwrap'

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
}

// 在週檢視拖拉既有 Booking 改期（ADR 0007 補充）：我的預約和會議室時程共用。
// 等待中的新時段記在這裡、由 place 蓋到事件上，不靠 FullCalendar 內部的狀態，事件重算或重新載入都不會讓方塊跳走。
export function useDragReschedule<T extends DraggableBooking>(options: {
  items: () => T[]
  canDrag: (booking: T) => boolean
  roomOf: (booking: T) => { id: string; name: string }
  // 重新載入，畫面以後端的狀態為準；會自己接住錯誤
  reload: () => Promise<void>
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
    return { ...b, ...moved, draggable: draggable.value.has(b.id) }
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
    let error: string | null = null
    try {
      await unwrap(
        api.POST('/bookings/{id}/reschedule', {
          params: { path: { id: current.id } },
          // 不帶預計人數，後端沿用原值
          body: { roomId: current.room.id, ...current.to, expectedAttendees: null },
        }),
      )
    } catch (e) {
      error = e instanceof Error ? e.message : '發生未知錯誤'
    }
    // 送出中換頁時 move 已經收掉，不再跳出對話框；還在行事曆畫面就重新載入
    if (unmounted) return
    current.error = error
    current.phase = error === null ? 'done' : 'failed'
    await options.reload()
    if (current.phase === 'done' && move.value === current) move.value = null
  }

  // 換週、換模式、換路由都收掉，送出中也一樣（請求不取消）
  const route = useRoute()
  watch(
    () => route.fullPath,
    () => (move.value = null),
  )

  return { move, place, start, close, confirm }
}
