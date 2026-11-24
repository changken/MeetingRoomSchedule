// 「現在」的唯一出口，對應後端的 IDateTimeProvider。
// 其他檔案不直接用 new Date() 或 Date.now()（ESLint 會擋），要現在就呼叫這裡。
export function currentTime(): Date {
  return new Date()
}
