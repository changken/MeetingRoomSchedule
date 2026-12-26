// 台北時間和 UTC 的換算。畫面上的時間一律走這裡，不跟瀏覽器時區走。
// Asia/Taipei 沒有日光節約時間，固定 +08:00。
const TAIPEI = 'Asia/Taipei'

/** 台北的日期（YYYY-MM-DD）加時間（HH:mm）轉成 UTC 的 ISO 字串，給 API 用。 */
export function taipeiToUtcIso(date: string, time: string): string {
  return new Date(`${date}T${time}:00+08:00`).toISOString()
}

const parts = new Intl.DateTimeFormat('en-CA', {
  timeZone: TAIPEI,
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
})

function taipeiParts(instant: string | Date) {
  const map: Record<string, string> = {}
  for (const p of parts.formatToParts(new Date(instant))) map[p.type] = p.value
  return map
}

/** UTC 時間點在台北的日期（YYYY-MM-DD）。 */
export function utcToTaipeiDate(instant: string | Date): string {
  const p = taipeiParts(instant)
  return `${p.year}-${p.month}-${p.day}`
}

/** UTC 時間點在台北的時間（HH:mm）。 */
export function utcToTaipeiTime(instant: string | Date): string {
  const p = taipeiParts(instant)
  return `${p.hour}:${p.minute}`
}

/** 日期（YYYY-MM-DD）加減天數，純日曆運算，不受時區影響。 */
export function addDays(date: string, days: number): string {
  const result = new Date(`${date}T00:00:00Z`)
  result.setUTCDate(result.getUTCDate() + days)
  return result.toISOString().slice(0, 10)
}

/** 台北日期（YYYY-MM-DD）是星期幾，0 = 星期日，與規則端點的 openDays 同一套。 */
export function weekdayOf(date: string): number {
  return new Date(`${date}T00:00:00Z`).getUTCDay()
}
