// 建立預約的 Idempotency-Key 對照（ADR 0005）。
// 表單開著的期間，相同內容用同一把 key，不同內容用新的 key；
// 內容改了又改回來時仍然用原本那把。表單關閉時整份丟掉。
// 不能用內容的雜湊當 key：已取消的預約用相同內容重新預約，會被當成重試而拿回已取消的那筆。
export interface BookingContent {
  roomId: string
  start: string
  end: string
  subject: string
  expectedAttendees: number
}

export function createKeyMap(newKey: () => string = () => crypto.randomUUID()) {
  const keys = new Map<string, string>()

  return {
    keyFor(content: BookingContent): string {
      // 欄位順序固定，同樣的內容一定得到同樣的字串
      const id = JSON.stringify([
        content.roomId,
        content.start,
        content.end,
        content.subject,
        content.expectedAttendees,
      ])
      let key = keys.get(id)
      if (!key) {
        key = newKey()
        keys.set(id, key)
      }
      return key
    },
    clear() {
      keys.clear()
    },
  }
}
